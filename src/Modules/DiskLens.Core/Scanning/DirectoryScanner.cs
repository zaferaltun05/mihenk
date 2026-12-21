using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using DiskLens.Core.Models;

namespace DiskLens.Core.Scanning;

public static class DirectoryScanner
{
    public static DiskScanReport Scan(
        string rootPath,
        bool findDuplicates = true,
        int maxLargest = 50,
        CancellationToken ct = default,
        Action<int, long>? onProgress = null)
    {
        if (!Directory.Exists(rootPath))
            throw new DirectoryNotFoundException($"Directory not found: {rootPath}");

        var sw = Stopwatch.StartNew();
        long totalBytes = 0;
        int totalFiles = 0, totalDirs = 0, denied = 0;

        var extStats = new ConcurrentDictionary<string, (long Bytes, int Count)>(StringComparer.OrdinalIgnoreCase);
        // Bounded top-K min-heap (O(K) memory instead of unbounded ConcurrentBag!)
        var largestGate = new object();
        var topLargestHeap = new PriorityQueue<FileEntrySummary, long>();
        var sizeBuckets = new ConcurrentDictionary<long, ConcurrentBag<string>>();
        var topChildren = new ConcurrentBag<TreeNodeSummary>();

        void RecordBounded(FileInfo fi, long len)
        {
            string ext = string.IsNullOrEmpty(fi.Extension) ? "(none)" : fi.Extension.ToLowerInvariant();
            extStats.AddOrUpdate(ext, (len, 1), (_, prev) => (prev.Bytes + len, prev.Count + 1));

            lock (largestGate)
            {
                if (topLargestHeap.Count < maxLargest)
                {
                    topLargestHeap.Enqueue(new FileEntrySummary(fi.Name, fi.FullName, ext, len, fi.LastWriteTimeUtc), len);
                }
                else if (topLargestHeap.TryPeek(out _, out long minSize) && len > minSize)
                {
                    topLargestHeap.Dequeue();
                    topLargestHeap.Enqueue(new FileEntrySummary(fi.Name, fi.FullName, ext, len, fi.LastWriteTimeUtc), len);
                }
            }

            if (findDuplicates && len >= 4096)
            {
                sizeBuckets.GetOrAdd(len, _ => []).Add(fi.FullName);
            }
        }

        // Enumerate top-level entries to partition parallel work cleanly
        var topDirs = new List<string>();
        var topFiles = new List<string>();
        try
        {
            topDirs.AddRange(Directory.GetDirectories(rootPath));
            topFiles.AddRange(Directory.GetFiles(rootPath));
        }
        catch (UnauthorizedAccessException)
        {
            Interlocked.Increment(ref denied);
        }

        // Process root-level files
        foreach (var f in topFiles)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var fi = new FileInfo(f);
                long len = fi.Length;
                Interlocked.Add(ref totalBytes, len);
                Interlocked.Increment(ref totalFiles);
                RecordBounded(fi, len);
                topChildren.Add(new TreeNodeSummary(fi.Name, fi.FullName, len, 1, false));
            }
            catch { Interlocked.Increment(ref denied); }
        }

        // Parallel scan across top-level subdirectories
        Parallel.ForEach(topDirs, new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount) }, dir =>
        {
            long subBytes = 0;
            int subFiles = 0, subDirs = 1;
            var stack = new Stack<string>();
            stack.Push(dir);

            while (stack.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                string current = stack.Pop();
                try
                {
                    foreach (var sub in Directory.EnumerateDirectories(current))
                    {
                        var attr = File.GetAttributes(sub);
                        if ((attr & FileAttributes.ReparsePoint) != 0) continue; // avoid junction/symlink loops
                        subDirs++;
                        stack.Push(sub);
                    }
                    foreach (var file in Directory.EnumerateFiles(current))
                    {
                        try
                        {
                            var fi = new FileInfo(file);
                            long len = fi.Length;
                            subBytes += len;
                            subFiles++;
                            RecordBounded(fi, len);
                            if ((subFiles & 511) == 0) onProgress?.Invoke(Volatile.Read(ref totalFiles) + subFiles, Volatile.Read(ref totalBytes) + subBytes);
                        }
                        catch { Interlocked.Increment(ref denied); }
                    }
                }
                catch { Interlocked.Increment(ref denied); }
            }

            Interlocked.Add(ref totalBytes, subBytes);
            Interlocked.Add(ref totalFiles, subFiles);
            Interlocked.Add(ref totalDirs, subDirs);
            onProgress?.Invoke(Volatile.Read(ref totalFiles), Volatile.Read(ref totalBytes));
            topChildren.Add(new TreeNodeSummary(Path.GetFileName(dir), dir, subBytes, subFiles, true));
        });

        var largest = new List<FileEntrySummary>(topLargestHeap.Count);
        while (topLargestHeap.Count > 0) largest.Add(topLargestHeap.Dequeue());
        largest.Sort((a, b) => b.SizeBytes.CompareTo(a.SizeBytes));
        var children = topChildren.OrderByDescending(c => c.SizeBytes).Take(40).ToList();
        var extList = extStats
            .Select(kv => new ExtensionBucket(
                kv.Key, kv.Value.Bytes, kv.Value.Count,
                totalBytes > 0 ? Math.Round(kv.Value.Bytes * 100.0 / totalBytes, 1) : 0))
            .OrderByDescending(e => e.TotalBytes)
            .Take(12)
            .ToList();

        var duplicates = findDuplicates ? FindDuplicates(sizeBuckets, ct) : [];
        sw.Stop();

        return new DiskScanReport
        {
            RootPath = rootPath,
            TotalBytes = totalBytes,
            TotalFiles = totalFiles,
            TotalDirectories = totalDirs,
            AccessDeniedCount = denied,
            DurationMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
            TopChildren = children,
            LargestFiles = largest,
            ExtensionBreakdown = extList,
            DuplicateGroups = duplicates
        };
    }

    private static void RecordFile(
        FileInfo fi, long len,
        ConcurrentDictionary<string, (long Bytes, int Count)> extStats,
        ConcurrentBag<FileEntrySummary> topLargest,
        ConcurrentDictionary<long, ConcurrentBag<string>> sizeBuckets,
        bool trackDup)
    {
        string ext = string.IsNullOrEmpty(fi.Extension) ? "(none)" : fi.Extension.ToLowerInvariant();
        extStats.AddOrUpdate(ext, (len, 1), (_, prev) => (prev.Bytes + len, prev.Count + 1));

        if (len >= 1024 || topLargest.Count < 100)
        {
            topLargest.Add(new FileEntrySummary(fi.Name, fi.FullName, ext, len, fi.LastWriteTimeUtc));
        }

        if (trackDup && len >= 4096) // skip tiny files < 4KB for fast duplicate scan
        {
            sizeBuckets.GetOrAdd(len, _ => []).Add(fi.FullName);
        }
    }

    private static List<DuplicateGroup> FindDuplicates(ConcurrentDictionary<long, ConcurrentBag<string>> sizeBuckets, CancellationToken ct)
    {
        var results = new List<DuplicateGroup>();
        foreach (var (size, bag) in sizeBuckets.Where(kv => kv.Value.Count > 1).OrderByDescending(kv => kv.Key))
        {
            ct.ThrowIfCancellationRequested();
            // Stage 2: Partial 4KB head hash
            var partialGroups = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var path in bag)
            {
                string? pHash = TryHashPartial(path, 4096);
                if (pHash is null) continue;
                if (!partialGroups.TryGetValue(pHash, out var list)) partialGroups[pHash] = list = [];
                list.Add(path);
            }

            // Stage 3: Full SHA-256 hash only for partial matches
            foreach (var group in partialGroups.Values.Where(l => l.Count > 1))
            {
                var fullGroups = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                foreach (var path in group)
                {
                    ct.ThrowIfCancellationRequested();
                    string? fHash = TryHashFull(path);
                    if (fHash is null) continue;
                    if (!fullGroups.TryGetValue(fHash, out var list)) fullGroups[fHash] = list = [];
                    list.Add(path);
                }

                foreach (var (sha, paths) in fullGroups.Where(kv => kv.Value.Count > 1))
                {
                    results.Add(new DuplicateGroup(sha[..16], size, size * (paths.Count - 1), paths));
                }
            }
            if (results.Count >= 50) break;
        }
        return results.OrderByDescending(d => d.ReclaimableBytes).ToList();
    }

    private static string? TryHashPartial(string path, int maxBytes)
    {
        try
        {
            using var fs = File.OpenRead(path);
            var buf = new byte[Math.Min(maxBytes, (int)Math.Min(fs.Length, maxBytes))];
            int read = fs.Read(buf, 0, buf.Length);
            return Convert.ToHexString(SHA256.HashData(buf.AsSpan(0, read)));
        }
        catch { return null; }
    }

    private static string? TryHashFull(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(fs));
        }
        catch { return null; }
    }

    public static string ToCsv(DiskScanReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Name,FullPath,Extension,SizeBytes,LastWriteUtc");
        foreach (var f in report.LargestFiles)
        {
            string Q(string s) => $"\"{s.Replace("\"", "\"\"")}\"";
            sb.AppendLine($"{Q(f.Name)},{Q(f.FullPath)},{f.Extension},{f.SizeBytes},{f.LastWriteUtc:O}");
        }
        return sb.ToString();
    }
}
