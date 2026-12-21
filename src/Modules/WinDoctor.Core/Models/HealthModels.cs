namespace WinDoctor.Core.Models;

public enum CheckSeverity { Healthy, Warning, Critical, Unknown }
public enum ProbeState { Available, Unavailable, PermissionDenied, Error }
public enum DoctorLanguage { En, Tr }

public sealed record DiskObservation(string Name, string Format, double TotalGb, double FreeGb, string? SmartStatus);
public sealed record TempObservation(int FileCount, long TotalBytes, int OldFileCount, long ReclaimableBytes);
public sealed record StartupEntry(string Name, string Scope, string Command);
public sealed record DriverIssue(string DeviceName, int ErrorCode, string ErrorMeaning);
public sealed record ServiceObservation(string ServiceName, string DisplayName, string Status);

public sealed record SystemObservations
{
    public required DateTimeOffset ScannedAtUtc { get; init; }
    public required string OsVersion { get; init; }
    public required IReadOnlyList<DiskObservation> Disks { get; init; }
    public required TempObservation TempFiles { get; init; }
    public required IReadOnlyList<StartupEntry> StartupItems { get; init; }
    public required bool PendingReboot { get; init; }
    public required int CriticalEvents72h { get; init; }
    public required IReadOnlyList<DriverIssue> DriverIssues { get; init; }
    public required IReadOnlyList<ServiceObservation> CoreServices { get; init; }
    public ProbeState EventLogProbeState { get; init; } = ProbeState.Available;
    public ProbeState DriverProbeState { get; init; } = ProbeState.Available;
    public ProbeState ServiceProbeState { get; init; } = ProbeState.Available;
    public ProbeState StartupProbeState { get; init; } = ProbeState.Available;
    public ProbeState RebootProbeState { get; init; } = ProbeState.Available;
}

public sealed record HealthCheckItem(
    string Id,
    string Category,
    CheckSeverity Severity,
    string Metric,
    string Summary,
    string? Recommendation,
    string? SuggestedFixId);

public sealed record FixDefinition(
    string Id,
    string NameEn,
    string NameTr,
    string CommandPreview,
    string DescriptionEn,
    string DescriptionTr,
    string RollbackNoteEn,
    string RollbackNoteTr,
    bool RequiresAdmin);

public sealed record DoctorReport
{
    public required DateTimeOffset ScannedAtUtc { get; init; }
    public required string OsVersion { get; init; }
    public required int HealthScore { get; init; }
    public int VerifiedChecks { get; init; }
    public int TotalChecks { get; init; }
    public required CheckSeverity OverallSeverity { get; init; }
    public required string Headline { get; init; }
    public required IReadOnlyList<HealthCheckItem> Checks { get; init; }
    public required IReadOnlyList<FixDefinition> AvailableFixes { get; init; }
}

public sealed record TempCleanupResult(int DeletedFiles, int SkippedLockedFiles, long FreedBytes);
