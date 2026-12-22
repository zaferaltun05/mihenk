using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FilePilot.Core.Models;

namespace FilePilot.Core.Engine;

public sealed class OperationExecutor
{
    private readonly string _journalDir;
    public static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public OperationExecutor(string journalDir)
    {
        _journalDir = journalDir;
        Directory.CreateDirectory(_journalDir);
    }

    public ExecutionJournal Execute(DryRunPlan plan)
    {
        if (plan.ConflictCount > 0)
            throw new InvalidOperationException("Cannot execute a plan that contains conflicts or invalid filenames.");

        var readyItems = plan.Items.Where(i => i.Status == PlanItemStatus.Ready).ToList();
        var journal = new ExecutionJournal
        {
            BatchId = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-") + Guid.NewGuid().ToString("N")[..6],
            ExecutedAtUtc = DateTimeOffset.UtcNow,
            RootFolder = plan.RootFolder,
            State = BatchState.InProgress,
            // Pre-record EVERY planned source -> destination as Pending BEFORE moving a single file!
            Moves = readyItems.Select(i => new ExecutedMove(i.SourcePath, i.DestinationPath, MoveStatus.Pending)).ToList()
        };

        // Write-Ahead Log: persist complete pending plan BEFORE moving a single file
        SaveJournalAtomic(journal);

        for (int idx = 0; idx < readyItems.Count; idx++)
        {
            var item = readyItems[idx];
            var entry = journal.Moves[idx];
            try
            {
                string? destDir = Path.GetDirectoryName(item.DestinationPath);
                if (!string.IsNullOrEmpty(destDir)) CreateFolder(destDir, journal);

                if (File.Exists(item.DestinationPath) && !SameFile(item.SourcePath, item.DestinationPath))
                {
                    entry.Status = MoveStatus.Failed;
                    journal.Errors.Add($"Skipped (target already exists): {item.DestinationRelative}");
                    SaveJournalAtomic(journal);
                    continue;
                }

                File.Move(item.SourcePath, item.DestinationPath);
                entry.Status = MoveStatus.Completed;
                SaveJournalAtomic(journal);
            }
            catch (Exception ex)
            {
                entry.Status = MoveStatus.Failed;
                journal.Errors.Add($"{item.SourceName}: {ex.Message}");
                SaveJournalAtomic(journal);
            }
        }

        journal.State = journal.Errors.Count == 0 ? BatchState.Completed : BatchState.PartiallyCompleted;
        SaveJournalAtomic(journal);
        return journal;
    }

    /// <summary>Only the letter case differs: for Windows both names are the same file.</summary>
    private static bool SameFile(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public ExecutionJournal Undo(string batchId)
    {
        string path = Path.Combine(_journalDir, $"{batchId}.json");
        if (!File.Exists(path))
            throw new FileNotFoundException("Undo journal not found.", path);

        var journal = JsonSerializer.Deserialize<ExecutionJournal>(File.ReadAllText(path, Encoding.UTF8), JsonOpts)
            ?? throw new InvalidDataException("Invalid journal file.");

        if (journal.Undone && journal.State == BatchState.Undone) return journal;

        int failedReverts = 0;
        for (int i = journal.Moves.Count - 1; i >= 0; i--)
        {
            var m = journal.Moves[i];
            if (m.Reverted || m.Status == MoveStatus.Failed) continue;

            try
            {
                bool srcExists = File.Exists(m.SourcePath) && !SameFile(m.SourcePath, m.DestinationPath);
                bool dstExists = File.Exists(m.DestinationPath);

                if (m.Status == MoveStatus.Pending)
                {
                    if (srcExists && !dstExists)
                    {
                        // Move never physically occurred before crash — safe no-op
                        m.Reverted = true;
                        SaveJournalAtomic(journal);
                        continue;
                    }
                    if (!srcExists && dstExists)
                    {
                        // Move physically completed right before crash — safely revert it!
                        string? srcDirP = Path.GetDirectoryName(m.SourcePath);
                        if (!string.IsNullOrEmpty(srcDirP)) Directory.CreateDirectory(srcDirP);
                        File.Move(m.DestinationPath, m.SourcePath);
                        m.Reverted = true;
                        m.Status = MoveStatus.Reverted;
                        SaveJournalAtomic(journal);
                        continue;
                    }
                    // Ambiguous state (both exist OR neither exists): NEVER overwrite or auto-move!
                    journal.Errors.Add(srcExists && dstExists
                        ? $"Ambiguous Pending move (both source and destination exist — manual choice required): {m.SourcePath}"
                        : $"Ambiguous Pending move (neither source nor destination found): {m.SourcePath}");
                    failedReverts++;
                    continue;
                }

                if (!dstExists)
                {
                    journal.Errors.Add($"Undo missing destination: {m.DestinationPath}");
                    failedReverts++;
                    continue;
                }
                if (srcExists)
                {
                    journal.Errors.Add($"Undo conflict (source occupied): {m.SourcePath}");
                    failedReverts++;
                    continue;
                }
                string? srcDir = Path.GetDirectoryName(m.SourcePath);
                if (!string.IsNullOrEmpty(srcDir)) Directory.CreateDirectory(srcDir);
                File.Move(m.DestinationPath, m.SourcePath);
                m.Reverted = true;
                m.Status = MoveStatus.Reverted;
                SaveJournalAtomic(journal);
            }
            catch (Exception ex)
            {
                journal.Errors.Add($"Undo failed for {m.DestinationPath}: {ex.Message}");
                failedReverts++;
            }
        }

        // Deepest first; only folders from the journal, and a folder that holds anything stays.
        foreach (var folder in journal.CreatedFolders.OrderByDescending(f => f.Length))
        {
            try { if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        // NEVER mark as Undone if any move (Completed or ambiguous Pending) failed to revert!
        bool allReverted = failedReverts == 0 && journal.Moves.Where(m => m.Status != MoveStatus.Failed).All(m => m.Reverted);
        journal.Undone = allReverted;
        journal.State = allReverted ? BatchState.Undone : BatchState.UndoIncomplete;
        SaveJournalAtomic(journal);
        return journal;
    }

    public IReadOnlyList<ExecutionJournal> FindIncompleteBatches() =>
        ListJournals().Where(j => j.State is BatchState.InProgress or BatchState.UndoIncomplete).ToList();

    public IReadOnlyList<ExecutionJournal> ListJournals()
    {
        if (!Directory.Exists(_journalDir)) return [];
        return Directory.GetFiles(_journalDir, "*.json")
            .OrderByDescending(f => f)
            .Take(30)
            .Select(f =>
            {
                try { return JsonSerializer.Deserialize<ExecutionJournal>(File.ReadAllText(f, Encoding.UTF8), JsonOpts); }
                catch { return null; }
            })
            .Where(j => j is not null)
            .Cast<ExecutionJournal>()
            .ToList();
    }

    /// <summary>Creates the folder and records every level that was not there before.</summary>
    private void CreateFolder(string path, ExecutionJournal journal)
    {
        var missing = new List<string>();
        for (var p = path; !string.IsNullOrEmpty(p) && !Directory.Exists(p); p = Path.GetDirectoryName(p)) missing.Add(p);
        if (missing.Count == 0) return;
        Directory.CreateDirectory(path);
        journal.CreatedFolders.AddRange(missing);
        SaveJournalAtomic(journal);
    }

    private void SaveJournalAtomic(ExecutionJournal journal)
    {
        string path = Path.Combine(_journalDir, $"{journal.BatchId}.json");
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(journal, JsonOpts), Encoding.UTF8);
        File.Move(tmp, path, overwrite: true);
    }
}
