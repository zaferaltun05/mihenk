using System.Text;
using System.Text.Json;
using BackupCheck.Core;

namespace Mihenk.App;

/// <summary>Compares a folder with its backup.</summary>
internal sealed partial class ModuleBridge
{
    private const int ShownIssues = 1000;
    private CancellationTokenSource? _backupCts;
    private CompareResult? _backup;

    private object CompareBackup(JsonElement p)
    {
        string source = (Str(p, "source") ?? "").Trim(' ', '"'), backup = (Str(p, "backup") ?? "").Trim(' ', '"');
        _backup = null;
        if (FolderComparer.Problem(source, backup) is { } problem) return new { problem };
        var cts = new CancellationTokenSource();
        Interlocked.Exchange(ref _backupCts, cts)?.Cancel();
        long last = 0;
        var r = _backup = FolderComparer.Compare(source, backup, Flag(p, "every", true), new Direct<CompareProgress>(x =>
        {
            if (Environment.TickCount64 - last < 100) return;
            last = Environment.TickCount64;
            Emit("backup.progress", x);
        }), cts.Token);
        return new { issues = r.Issues.Take(ShownIssues), issueCount = r.Issues.Count, r.Same, r.SameBytes, r.SameByDate, r.OnlyInBackup, r.Finished };
    }

    /// <summary>The interface sends its own words, so the file reads like the screen.</summary>
    private async Task<object> ExportBackupAsync(JsonElement p)
    {
        if (_backup is not { } result) return new { saved = false };
        var words = p.GetProperty("words").Deserialize<Dictionary<string, string>>() ?? [];
        string Word(string key) => words.GetValueOrDefault(key, key);
        var csv = CsvReport.Build(result, i => Word(JsonNamingPolicy.CamelCase.ConvertName(i.Kind.ToString())), i => i.Detail.Length == 0 ? "" : Word(i.Detail), Word("colKind"), Word("colFile"), Word("colBytes"), Word("colDetail"));
        return await SaveAsync($"mihenk-yedek-{DateTime.Now:yyyyMMdd}.csv", "CSV (*.csv)|*.csv", f => File.WriteAllText(f, csv, new UTF8Encoding(true)));
    }
}
