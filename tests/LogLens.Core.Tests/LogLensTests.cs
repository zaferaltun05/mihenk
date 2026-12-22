using LogLens.Core.Indexing;
using Xunit;

namespace LogLens.Core.Tests;

public sealed class LogLensTests
{
    [Fact]
    public void StreamingLogIndex_IndexesLevelsHistogramAndFiltersAccurately()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"ll-test-{Guid.NewGuid():N}.log");
        try
        {
            var lines = new List<string>();
            for (int i = 1; i <= 500; i++)
            {
                string lvl = i % 50 == 0 ? "ERROR" : i % 20 == 0 ? "WARN" : "INFO";
                lines.Add($"2026-12-21 12:00:{i % 60:D2} [{lvl}] Worker job #{i} completed");
            }
            File.WriteAllLines(tmp, lines);

            var idx = StreamingLogIndex.Build(tmp, stride: 32);
            Assert.Equal(500, idx.Summary.TotalLines);
            Assert.Equal(10, idx.Summary.ErrorCount);
            Assert.Equal(20, idx.Summary.WarnCount); // multiples of 20 not divisible by 50 -> 25 - 5 = 20
            Assert.Equal(24, idx.Summary.HistogramBuckets.Count);

            var errors = idx.ReadPage(1, 50, levelFilter: LogLevel.Error);
            Assert.Equal(10, errors.Count);
            Assert.All(errors, e => Assert.Equal(LogLevel.Error, e.Level));

            var rxMatch = idx.ReadPage(1, 50, query: @"job #100\b", useRegex: true);
            Assert.Single(rxMatch);
            Assert.Equal(100, rxMatch[0].LineNumber);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }

    [Fact]
    public void StreamingLogIndex_MalformedRegex_ReturnsEmptyWithoutCrashing()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"ll-rx-{Guid.NewGuid():N}.log");
        try
        {
            File.WriteAllText(tmp, "2026-12-21 12:00:00 [INFO] Hello\n");
            var idx = StreamingLogIndex.Build(tmp);
            var res = idx.ReadPage(1, 20, query: "[unclosed", useRegex: true);
            Assert.Empty(res);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }

    [Fact]
    public void StreamingLogIndex_ExportHasNo5000Cap_AndLiveTailReadsAppendedLines()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"ll-big-{Guid.NewGuid():N}.log");
        string exp = Path.Combine(Path.GetTempPath(), $"ll-exp-{Guid.NewGuid():N}.log");
        try
        {
            using (var sw = new StreamWriter(tmp))
            {
                for (int i = 1; i <= 6500; i++)
                    sw.WriteLine($"2026-12-21 12:00:00 [INFO] Event line {i}");
            }

            var idx = StreamingLogIndex.Build(tmp, stride: 128);
            Assert.Equal(6500, idx.Summary.TotalLines);

            // Random-access page seek past line 6000
            var page = idx.ReadPage(6200, 50);
            Assert.Equal(50, page.Count);
            Assert.Equal(6200, page[0].LineNumber);

            // Streaming export writes ALL 6500 lines (no 5000 cap!)
            long exported = idx.ExportFilteredStream(exp);
            Assert.Equal(6500, exported);
            Assert.Equal(6500, File.ReadLines(exp).Count());

            // Live tail reads newly appended lines only
            File.AppendAllText(tmp, "2026-12-21 12:01:00 [ERROR] Newly appended tail alert\n");
            var tailed = idx.ReadAppendedTail(6500);
            Assert.Single(tailed);
            Assert.Equal(LogLevel.Error, tailed[0].Level);
            Assert.Equal(6501, tailed[0].LineNumber);

            // A line that is still being written comes later, in one piece
            File.AppendAllText(tmp, "2026-12-21 12:02:00 [WARN] half");
            Assert.Empty(idx.ReadAppendedTail(6501));
            File.AppendAllText(tmp, " done\n");
            Assert.Equal("2026-12-21 12:02:00 [WARN] half done", Assert.Single(idx.ReadAppendedTail(6501)).Text);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
            if (File.Exists(exp)) File.Delete(exp);
        }
    }
}
