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
        var map = new ConcurrentBag<FolderGroup>();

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

        // All folders share one work list, so a single huge top-level folder still uses every core.
        var tops = topDirs.Where(d => !IsLink(d)).Select(d => new Folder(d, 1)).ToList();
        var work = new ConcurrentStack<(string Path, Folder Counted)>(tops.Select(t => (t.FullPath, t)));
        int open = work.Count, workers = Math.Clamp(Environment.ProcessorCount, 2, 12);

        void ScanFolder(string current, Folder counted)
        {
            long bytes = 0;
            int files = 0;
            try
            {
                // One pass: the enumeration already carries attributes, sizes and dates.
                foreach (var entry in new DirectoryInfo(current).EnumerateFileSystemInfos())
                {
                    if (entry is not FileInfo fi)
                    {
                        if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) continue; // avoid junction/symlink loops
                        Interlocked.Increment(ref open);
                        work.Push((entry.FullName, counted.Depth < MapDepth ? counted.Add(entry.FullName) : counted));
                        continue;
                    }
                    try
                    {
                        long len = fi.Length;
                        bytes += len;
                        files++;
                        RecordBounded(fi, len);
                    }
                    catch { Interlocked.Increment(ref denied); }
                }
            }
            catch { Interlocked.Increment(ref denied); }
            counted.Count(bytes, files);
            Interlocked.Increment(ref totalDirs);
            int filesNow = Interlocked.Add(ref totalFiles, files);
            long bytesNow = Interlocked.Add(ref totalBytes, bytes);
            onProgress?.Invoke(filesNow, bytesNow);
        }

        Parallel.For(0, workers, new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = workers }, _ =>
        {
            while (Volatile.Read(ref open) > 0)
            {
                ct.ThrowIfCancellationRequested();
                if (!work.TryPop(out var next)) { Thread.Sleep(1); continue; }
                try { ScanFolder(next.Path, next.Counted); }
                finally { Interlocked.Decrement(ref open); }
            }
        });

        foreach (var t in tops)
        {
            topChildren.Add(new TreeNodeSummary(Path.GetFileName(t.FullPath), t.FullPath, t.TotalBytes(), t.TotalFiles(), true));
            if (t.TotalBytes() > 0) map.Add(t.ToGroup(rootPath));
        }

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
            Map = BuildMap(map, topChildren, rootPath),
            LargestFiles = largest,
            ExtensionBreakdown = extList,
            DuplicateGroups = duplicates
        };
    }

    private const int MapDepth = 5;

    /// <summary>Sizes of the upper folder levels; everything below counts towards its nearest one.</summary>
    private sealed class Folder(string path, int depth)
    {
        private readonly List<Folder> _children = []; // only the worker that lists this folder adds to it
        private long _bytes;
        private int _files;

        public int Depth => depth;
        public string FullPath => path;

        public Folder Add(string childPath)
        {
            var c = new Folder(childPath, depth + 1);
            _children.Add(c);
            return c;
        }

        public void Count(long bytes, int files)
        {
            Interlocked.Add(ref _bytes, bytes);
            Interlocked.Add(ref _files, files);
        }

        public long TotalBytes() => _bytes + _children.Sum(c => c.TotalBytes());
        public int TotalFiles() => _files + _children.Sum(c => c.TotalFiles());

        /// <summary>Steps into a folder that holds nearly everything, so "Users" becomes "Users\\Name".</summary>
        public FolderGroup ToGroup(string root)
        {
            long total = TotalBytes();
            var sized = _children.Select(c => (Folder: c, Size: c.TotalBytes())).Where(c => c.Size > 0).OrderByDescending(c => c.Size).ToList();
            if (depth < MapDepth - 1 && sized.Count > 0 && sized[0].Size >= total * 0.85) return sized[0].Folder.ToGroup(root);
            var shown = sized.Take(24).Select(c => new TreeNodeSummary(Path.GetFileName(c.Folder.FullPath), c.Folder.FullPath, c.Size, c.Folder.TotalFiles(), true)).ToList();
            // Files directly in the folder and the small rest share one block without a name.
            long rest = _bytes + sized.Skip(24).Sum(c => c.Size);
            if (rest > 0) shown.Add(new TreeNodeSummary("", path, rest, 0, true));
            return new FolderGroup(Path.GetRelativePath(root, path), path, total, shown);
        }
    }

    private static bool IsLink(string dir)
    {
        try { return (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static List<FolderGroup> BuildMap(IEnumerable<FolderGroup> groups, IEnumerable<TreeNodeSummary> top, string root)
    {
        var files = top.Where(t => !t.IsDirectory && t.SizeBytes > 0).OrderByDescending(t => t.SizeBytes).ToList();
        var all = groups.ToList();
        if (files.Count > 0) all.Add(new FolderGroup("", root, files.Sum(f => f.SizeBytes), files.Take(24).ToList()));
        return all.OrderByDescending(g => g.SizeBytes).Take(16).ToList();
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
