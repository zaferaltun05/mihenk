namespace BackupCheck.Core;

public enum IssueKind { Missing, Different, Unreadable, CloudOnly, LinkSkipped }

/// <param name="RelativePath">Path below the chosen folder.</param>
public sealed record Issue(IssueKind Kind, string RelativePath, long Bytes, string Detail = "");

/// <param name="Finished">False when the check was cancelled: the numbers then cover only a part.</param>
/// <param name="OnlyInBackup">Files that exist only in the backup. Usually files deleted since; not a problem by itself.</param>
public sealed record CompareResult(IReadOnlyList<Issue> Issues, int Same, long SameBytes, int SameByDate, int OnlyInBackup, bool Finished)
{
    /// <summary>True only when every file was found in the backup and nothing had to be left out.</summary>
    public bool Complete => Finished && Issues.Count == 0;
}

public sealed record CompareProgress(int Done, int Total, string RelativePath);

/// <summary>Compares a folder with its backup. Files are only opened for reading; nothing is written, moved or deleted.</summary>
public static class FolderComparer
{
    private const FileAttributes RecallOnOpen = (FileAttributes)0x40000, RecallOnDataAccess = (FileAttributes)0x400000;

    /// <summary>File systems store times with different precision (FAT: two seconds).</summary>
    private static readonly TimeSpan TimeTolerance = TimeSpan.FromSeconds(2);

    private sealed class Tree
    {
        public readonly Dictionary<string, FileInfo> Files = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> ClosedFolders = [];
        public readonly List<string> Links = [];
    }

    /// <summary>Null when the two folders can be compared, otherwise the reason.</summary>
    public static string? Problem(string source, string backup)
    {
        if (!Directory.Exists(source)) return "sourceMissing";
        if (!Directory.Exists(backup)) return "backupMissing";
        string a = Path.GetFullPath(source).TrimEnd('\\', '/') + '\\', b = Path.GetFullPath(backup).TrimEnd('\\', '/') + '\\';
        if (a.Equals(b, StringComparison.OrdinalIgnoreCase)) return "sameFolder";
        return a.StartsWith(b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a, StringComparison.OrdinalIgnoreCase) ? "nested" : null;
    }

    /// <param name="everyByte">
    /// True compares the content of every file. False trusts files with the same size and date,
    /// which is fast but cannot see damage that left both unchanged.
    /// </param>
    public static CompareResult Compare(string source, string backup, bool everyByte, IProgress<CompareProgress>? progress = null, CancellationToken ct = default)
    {
        if (Problem(source, backup) is { } problem) throw new ArgumentException(problem);
        var issues = new List<Issue>();
        int same = 0, byDate = 0, done = 0;
        long sameBytes = 0;
        Tree from, to;
        try { from = Read(source, ct); to = Read(backup, ct); }
        catch (OperationCanceledException) { return new([], 0, 0, 0, 0, false); }

        issues.AddRange(from.ClosedFolders.Select(f => new Issue(IssueKind.Unreadable, f, 0, "folder")));
        issues.AddRange(from.Links.Select(f => new Issue(IssueKind.LinkSkipped, f, 0)));

        foreach (var (path, file) in from.Files.OrderBy(f => f.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            if (ct.IsCancellationRequested) return Result(false);
            progress?.Report(new(done++, from.Files.Count, path));
            try
            {
                if (!to.Files.TryGetValue(path, out var copy))
                {
                    // A file below a backup folder that could not be opened may well be there.
                    bool unknown = to.ClosedFolders.Concat(to.Links).Any(f => path.StartsWith(f + '\\', StringComparison.OrdinalIgnoreCase) || path.Equals(f, StringComparison.OrdinalIgnoreCase));
                    issues.Add(new(unknown ? IssueKind.Unreadable : IssueKind.Missing, path, file.Length, unknown ? "backup" : ""));
                    continue;
                }
                if (file.Length != copy.Length)
                {
                    issues.Add(new(IssueKind.Different, path, file.Length, copy.LastWriteTimeUtc < file.LastWriteTimeUtc - TimeTolerance ? "older" : "size"));
                    continue;
                }
                bool sameDate = (file.LastWriteTimeUtc - copy.LastWriteTimeUtc).Duration() <= TimeTolerance;
                if (!everyByte && sameDate) { same++; byDate++; sameBytes += file.Length; continue; }
                // Reading an online-only file would download it.
                if (OnlineOnly(file) || OnlineOnly(copy)) { issues.Add(new(IssueKind.CloudOnly, path, file.Length)); continue; }
                if (SameContent(file.FullName, copy.FullName, ct)) { same++; sameBytes += file.Length; }
                else issues.Add(new(IssueKind.Different, path, file.Length, sameDate ? "content" : copy.LastWriteTimeUtc < file.LastWriteTimeUtc ? "older" : "content"));
            }
            catch (OperationCanceledException) { return Result(false); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { issues.Add(new(IssueKind.Unreadable, path, 0, e.Message)); }
        }
        return Result(true);

        CompareResult Result(bool finished) =>
            new(issues.OrderBy(i => i.Kind).ToList(), same, sameBytes, byDate, to.Files.Keys.Count(k => !from.Files.ContainsKey(k)), finished);
    }

    private static Tree Read(string root, CancellationToken ct)
    {
        var tree = new Tree();
        root = Path.GetFullPath(root);
        var folders = new Stack<DirectoryInfo>([new DirectoryInfo(root)]);
        while (folders.TryPop(out var folder))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                foreach (var entry in folder.EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }))
                {
                    string relative = Path.GetRelativePath(root, entry.FullName);
                    // Links can lead in circles or out of the folder. OneDrive files are reparse points too, but not links.
                    if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint) && entry.LinkTarget is not null) tree.Links.Add(relative);
                    else if (entry is DirectoryInfo sub) folders.Push(sub);
                    else tree.Files[relative] = (FileInfo)entry;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { tree.ClosedFolders.Add(Path.GetRelativePath(root, folder.FullName)); }
        }
        if (tree.ClosedFolders.Contains(".")) throw new IOException($"The folder cannot be read: {root}");
        return tree;
    }

    private static bool OnlineOnly(FileInfo file) => (file.Attributes & (RecallOnOpen | RecallOnDataAccess | FileAttributes.Offline)) != 0;

    private static bool SameContent(string a, string b, CancellationToken ct)
    {
        const int size = 1 << 20;
        var options = new FileStreamOptions { Mode = FileMode.Open, Access = FileAccess.Read, Share = FileShare.ReadWrite | FileShare.Delete, Options = FileOptions.SequentialScan, BufferSize = 0 };
        using var x = new FileStream(a, options);
        using var y = new FileStream(b, options);
        byte[] p = new byte[size], q = new byte[size];
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            int n = x.ReadAtLeast(p, size, false), m = y.ReadAtLeast(q, size, false);
            if (n != m || !p.AsSpan(0, n).SequenceEqual(q.AsSpan(0, m))) return false;
            if (n < size) return true;
        }
    }
}
