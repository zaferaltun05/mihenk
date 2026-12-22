using BackupCheck.Core;
using Xunit;

namespace BackupCheck.Core.Tests;

public sealed class FolderComparerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("backupcheck").FullName;
    private static readonly DateTime Day = new(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc);

    private string Source => Path.Combine(_root, "source");
    private string Backup => Path.Combine(_root, "backup");

    public FolderComparerTests()
    {
        Directory.CreateDirectory(Source);
        Directory.CreateDirectory(Backup);
    }

    public void Dispose() => Directory.Delete(_root, true);

    private static void Put(string root, string path, string text, DateTime? date = null)
    {
        string file = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        File.SetLastWriteTimeUtc(file, date ?? Day);
    }

    private void Both(string path, string text) { Put(Source, path, text); Put(Backup, path, text); }

    [Fact]
    public void FindsMissingChangedAndExtraFiles()
    {
        Both(@"a\same.txt", "same");
        Put(Source, @"a\new.txt", "new");
        Put(Source, "grown.txt", "longer text", Day.AddDays(1));
        Put(Backup, "grown.txt", "text");
        Put(Backup, "deleted.txt", "x");

        var r = FolderComparer.Compare(Source, Backup, everyByte: false);

        Assert.Equal([new(IssueKind.Missing, @"a\new.txt", 3), new(IssueKind.Different, "grown.txt", 11, "older")], r.Issues);
        Assert.Equal((1, 1, 1), (r.Same, r.SameByDate, r.OnlyInBackup));
        Assert.False(r.Complete);
    }

    [Fact]
    public void SilentDamage_IsSeenOnlyWhenEveryByteIsCompared()
    {
        Put(Source, "photo.jpg", "good content");
        Put(Backup, "photo.jpg", "bad! content");

        Assert.True(FolderComparer.Compare(Source, Backup, everyByte: false).Complete);
        var full = FolderComparer.Compare(Source, Backup, everyByte: true);
        Assert.Equal(new Issue(IssueKind.Different, "photo.jpg", 12, "content"), Assert.Single(full.Issues));
    }

    [Fact]
    public void QuickCheck_ReadsFilesWhoseDateDiffers()
    {
        Put(Source, "copied.txt", "equal");
        Put(Backup, "copied.txt", "equal", Day.AddHours(3));
        Put(Source, "edited.txt", "12345", Day.AddHours(3));
        Put(Backup, "edited.txt", "12x45");

        var r = FolderComparer.Compare(Source, Backup, everyByte: false);

        Assert.Equal((1, 0), (r.Same, r.SameByDate));
        Assert.Equal(new Issue(IssueKind.Different, "edited.txt", 5, "older"), Assert.Single(r.Issues));
    }

    [Fact]
    public void LockedFile_IsReportedNotCountedAsSame()
    {
        Both("locked.db", "data");
        using var _ = new FileStream(Path.Combine(Backup, "locked.db"), FileMode.Open, FileAccess.Read, FileShare.None);

        var r = FolderComparer.Compare(Source, Backup, everyByte: true);

        Assert.Equal(IssueKind.Unreadable, Assert.Single(r.Issues).Kind);
        Assert.Equal(0, r.Same);
    }

    [Fact]
    public void Cancelled_IsNeverComplete()
    {
        Both("a.txt", "a");
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.False(FolderComparer.Compare(Source, Backup, true, null, stop.Token).Complete);
    }

    [Fact]
    public void RefusesFoldersThatContainEachOther()
    {
        Directory.CreateDirectory(Path.Combine(Source, "backup"));
        Assert.Equal("nested", FolderComparer.Problem(Source, Path.Combine(Source, "backup")));
        Assert.Equal("sameFolder", FolderComparer.Problem(Source, Source.ToUpperInvariant() + "\\"));
        Assert.Null(FolderComparer.Problem(Source, Backup));
        Assert.Null(FolderComparer.Problem(Source, CreateSibling()));
    }

    private string CreateSibling() => Directory.CreateDirectory(Source + "-copy").FullName;

    [Fact]
    public void Csv_NeutralisesFormulas()
    {
        var r = new CompareResult([new(IssueKind.Missing, "=cmd|x\"y", 5)], 0, 0, 0, 0, true);
        Assert.Contains("\"'=cmd|x\"\"y\"", CsvReport.Build(r, i => i.Kind.ToString(), i => i.Detail, "Kind", "File", "Bytes", "Detail"));
    }
}
