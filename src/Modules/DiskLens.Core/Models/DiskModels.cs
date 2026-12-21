namespace DiskLens.Core.Models;

public sealed record TreeNodeSummary(string Name, string FullPath, long SizeBytes, int FileCount, bool IsDirectory);

public sealed record FileEntrySummary(string Name, string FullPath, string Extension, long SizeBytes, DateTime LastWriteUtc);

public sealed record ExtensionBucket(string Extension, long TotalBytes, int FileCount, double SharePct);

public sealed record DuplicateGroup(string Sha256, long FileSizeBytes, long ReclaimableBytes, IReadOnlyList<string> Paths);

/// <summary>One block of the disk map: a folder and its largest direct children.</summary>
public sealed record FolderGroup(string Name, string FullPath, long SizeBytes, IReadOnlyList<TreeNodeSummary> Children);

public sealed record DiskScanReport
{
    public required string RootPath { get; init; }
    public required long TotalBytes { get; init; }
    public required int TotalFiles { get; init; }
    public required int TotalDirectories { get; init; }
    public required int AccessDeniedCount { get; init; }
    public required double DurationMs { get; init; }
    public required IReadOnlyList<TreeNodeSummary> TopChildren { get; init; }
    public IReadOnlyList<FolderGroup> Map { get; init; } = [];
    public required IReadOnlyList<FileEntrySummary> LargestFiles { get; init; }
    public required IReadOnlyList<ExtensionBucket> ExtensionBreakdown { get; init; }
    public required IReadOnlyList<DuplicateGroup> DuplicateGroups { get; init; }
}
