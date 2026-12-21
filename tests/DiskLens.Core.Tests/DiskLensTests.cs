using DiskLens.Core.Scanning;
using Xunit;

namespace DiskLens.Core.Tests;

public sealed class DiskLensTests
{
    [Fact]
    public void DirectoryScanner_ScansSizesExtensionsAndExactDuplicates()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"dl-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(dir, "sub"));
        try
        {
            byte[] dupPayload = new byte[8192];
            Random.Shared.NextBytes(dupPayload);
            File.WriteAllBytes(Path.Combine(dir, "video-a.mp4"), dupPayload);
            File.WriteAllBytes(Path.Combine(dir, "sub", "video-copy.mp4"), dupPayload);
            File.WriteAllBytes(Path.Combine(dir, "unique.pdf"), new byte[12000]);

            var report = DirectoryScanner.Scan(dir, findDuplicates: true);

            Assert.Equal(3, report.TotalFiles);
            Assert.Equal(8192 * 2 + 12000, report.TotalBytes);
            Assert.Equal(report.TotalBytes, report.Map.Sum(g => g.SizeBytes));
            Assert.All(report.Map, g => Assert.Equal(g.SizeBytes, g.Children.Sum(c => c.SizeBytes)));
            Assert.Single(report.DuplicateGroups);
            Assert.Equal(8192, report.DuplicateGroups[0].ReclaimableBytes);
            Assert.Equal(2, report.DuplicateGroups[0].Paths.Count);
            Assert.Contains(report.ExtensionBreakdown, e => e.Extension == ".mp4" && e.FileCount == 2);

            string csv = DirectoryScanner.ToCsv(report);
            Assert.Contains("unique.pdf", csv);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void DirectoryScanner_MissingFolder_ThrowsDirectoryNotFound()
    {
        Assert.Throws<DirectoryNotFoundException>(() => DirectoryScanner.Scan(Path.Combine(Path.GetTempPath(), "nonexistent-" + Guid.NewGuid())));
    }

    [Fact]
    public void DirectoryScanner_RespectsCancellationAndBoundedTopK()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"dl-cancel-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            for (int i = 1; i <= 25; i++)
                File.WriteAllBytes(Path.Combine(dir, $"f{i:D2}.bin"), new byte[i * 100]);

            var rep = DirectoryScanner.Scan(dir, findDuplicates: false, maxLargest: 5);
            Assert.Equal(5, rep.LargestFiles.Count);
            Assert.Equal(2500, rep.LargestFiles[0].SizeBytes);

            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Assert.Throws<OperationCanceledException>(() => DirectoryScanner.Scan(dir, ct: cts.Token));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
