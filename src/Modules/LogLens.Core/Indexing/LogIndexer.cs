using System.Text;
using System.Text.RegularExpressions;

namespace LogLens.Core.Indexing;

public enum LogLevel { Unknown, Debug, Info, Warn, Error }

public sealed record LogLine(long LineNumber, LogLevel Level, string? Timestamp, string Text);

public sealed record LogIndexSummary(
    string FilePath,
    long FileSizeBytes,
    long TotalLines,
    long ErrorCount,
    long WarnCount,
    long InfoCount,
    double IndexDurationMs,
    IReadOnlyList<long> HistogramBuckets);

public sealed class StreamingLogIndex
{
    private readonly string _filePath;
    private readonly List<long> _sparseOffsets;
    private readonly int _stride;

    public LogIndexSummary Summary { get; }
    public long LastIndexedByteOffset { get; private set; }

    private StreamingLogIndex(string filePath, List<long> sparseOffsets, int stride, long lastByteOffset, LogIndexSummary summary)
    {
        _filePath = filePath;
        _sparseOffsets = sparseOffsets;
        _stride = stride;
        LastIndexedByteOffset = lastByteOffset;
        Summary = summary;
    }

    public static StreamingLogIndex Build(string filePath, int stride = 128, CancellationToken ct = default)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("Log file not found.", filePath);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var fi = new FileInfo(filePath);
        long size = fi.Length;
        var offsets = new List<long> { 0 };
        var buckets = new long[24];
        long totalLines = 0, errors = 0, warns = 0, infos = 0;

        // Byte-accurate sparse offset scan (UTF-8 / ASCII streaming, O(1) buffer)
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536);
        byte[] buf = new byte[65536];
        var lineBytes = new List<byte>(256);
        long pos = 0;
        int read;
        while ((read = fs.Read(buf, 0, buf.Length)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            for (int i = 0; i < read; i++)
            {
                byte b = buf[i];
                pos++;
                if (b == (byte)'\n')
                {
                    ProcessLine(lineBytes, pos, size, stride, offsets, buckets, ref totalLines, ref errors, ref warns, ref infos);
                    lineBytes.Clear();
                }
                else if (b != (byte)'\r' && lineBytes.Count < 4096)
                {
                    lineBytes.Add(b);
                }
            }
        }
        if (lineBytes.Count > 0)
        {
            ProcessLine(lineBytes, pos, size, stride, offsets, buckets, ref totalLines, ref errors, ref warns, ref infos);
        }

        sw.Stop();
        var summary = new LogIndexSummary(filePath, size, totalLines, errors, warns, infos, Math.Round(sw.Elapsed.TotalMilliseconds, 1), buckets);
        return new StreamingLogIndex(filePath, offsets, stride, pos, summary);
    }

    private static void ProcessLine(
        List<byte> lineBytes, long nextBytePos, long totalSize, int stride,
        List<long> offsets, long[] buckets,
        ref long totalLines, ref long errors, ref long warns, ref long infos)
    {
        totalLines++;
        string line = Encoding.UTF8.GetString(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(lineBytes));
        var lvl = DetectLevel(line);
        if (lvl == LogLevel.Error) errors++;
        else if (lvl == LogLevel.Warn) warns++;
        else if (lvl == LogLevel.Info) infos++;

        int bucketIdx = totalSize > 0 ? (int)Math.Clamp((nextBytePos * 24) / Math.Max(1, totalSize), 0, 23) : 0;
        buckets[bucketIdx]++;

        if (totalLines % stride == 0)
        {
            offsets.Add(nextBytePos);
        }
    }

    public IReadOnlyList<LogLine> ReadPage(long startLine, int pageSize, string? query = null, bool useRegex = false, LogLevel? levelFilter = null)
    {
        startLine = Math.Max(1, startLine);
        var results = new List<LogLine>(Math.Min(pageSize, 500));
        Regex? rx = null;
        if (useRegex && !string.IsNullOrEmpty(query))
        {
            try { rx = new Regex(query, RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromMilliseconds(200)); }
            catch { return results; }
        }

        // O(1) seek using sparse byte offset index!
        int chunkIdx = (int)Math.Min((startLine - 1) / _stride, _sparseOffsets.Count - 1);
        long seekByte = _sparseOffsets[chunkIdx];
        long lineNo = (long)chunkIdx * _stride;

        using var fs = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536);
        fs.Seek(seekByte, SeekOrigin.Begin);
        using var reader = new StreamReader(fs, Encoding.UTF8, true, 65536);

        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            lineNo++;
            if (lineNo < startLine) continue;
            var lvl = DetectLevel(line);
            if (levelFilter.HasValue && lvl != levelFilter.Value) continue;
            if (!string.IsNullOrEmpty(query))
            {
                bool match = rx is not null ? rx.IsMatch(line) : line.Contains(query, StringComparison.OrdinalIgnoreCase);
                if (!match) continue;
            }
            results.Add(new LogLine(lineNo, lvl, ExtractTimestamp(line), line));
            if (results.Count >= pageSize) break;
        }
        return results;
    }

    // Unlimited streaming export (ZERO 5000-line cap, constant O(1) memory!)
    public long ExportFilteredStream(string outputPath, string? query = null, bool useRegex = false, LogLevel? levelFilter = null, CancellationToken ct = default)
    {
        Regex? rx = null;
        if (useRegex && !string.IsNullOrEmpty(query))
        {
            rx = new Regex(query, RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromMilliseconds(200));
        }

        long exported = 0;
        using var inFs = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536);
        using var reader = new StreamReader(inFs, Encoding.UTF8, true, 65536);
        using var writer = new StreamWriter(outputPath, false, Encoding.UTF8, 65536);

        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            ct.ThrowIfCancellationRequested();
            var lvl = DetectLevel(line);
            if (levelFilter.HasValue && lvl != levelFilter.Value) continue;
            if (!string.IsNullOrEmpty(query))
            {
                bool match = rx is not null ? rx.IsMatch(line) : line.Contains(query, StringComparison.OrdinalIgnoreCase);
                if (!match) continue;
            }
            writer.WriteLine(line);
            exported++;
        }
        return exported;
    }

    // Live tail: reads ONLY newly appended bytes since LastIndexedByteOffset
    public IReadOnlyList<LogLine> ReadAppendedTail(long currentLineNumber)
    {
        var appended = new List<LogLine>();
        var fi = new FileInfo(_filePath);
        if (!fi.Exists || fi.Length <= LastIndexedByteOffset) return appended;

        // Only whole lines are taken: the program may still be writing the last one.
        using var fs = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 16384);
        fs.Seek(LastIndexedByteOffset, SeekOrigin.Begin);
        var block = new byte[Math.Min(fi.Length - LastIndexedByteOffset, 4 << 20)];
        int read = fs.ReadAtLeast(block, block.Length, false), end = block.AsSpan(0, read).LastIndexOf((byte)'\n') + 1;
        if (end == 0 && read == 4 << 20) end = read;
        if (end == 0) return appended;
        using var reader = new StringReader(Encoding.UTF8.GetString(block, 0, end));
        string? line;
        long ln = currentLineNumber;
        while ((line = reader.ReadLine()) is not null)
        {
            ln++;
            appended.Add(new LogLine(ln, DetectLevel(line), ExtractTimestamp(line), line));
        }
        LastIndexedByteOffset += end;
        return appended;
    }

    public static LogLevel DetectLevel(string line)
    {
        if (line.Contains("ERROR", StringComparison.OrdinalIgnoreCase) || line.Contains("FATAL", StringComparison.OrdinalIgnoreCase) || line.Contains("CRIT", StringComparison.OrdinalIgnoreCase))
            return LogLevel.Error;
        if (line.Contains("WARN", StringComparison.OrdinalIgnoreCase))
            return LogLevel.Warn;
        if (line.Contains("INFO", StringComparison.OrdinalIgnoreCase))
            return LogLevel.Info;
        if (line.Contains("DEBUG", StringComparison.OrdinalIgnoreCase) || line.Contains("TRACE", StringComparison.OrdinalIgnoreCase))
            return LogLevel.Debug;
        return LogLevel.Unknown;
    }

    public static string? ExtractTimestamp(string line)
    {
        if (line.Length >= 19 && char.IsDigit(line[0]) && line[4] == '-' && line[7] == '-')
            return line[..19];
        return null;
    }
}
