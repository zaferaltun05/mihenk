namespace HelpdeskKit.Core.Models;

public enum KitLanguage { En, Tr }

public sealed record DriveSummary(string Name, string Format, double TotalGb, double FreeGb, double UsedPercent);

public sealed record AdapterSummary(string Name, string Type, string Status, string Ipv4, string Mac, string Gateway);

public sealed record SystemSnapshot
{
    public required DateTimeOffset CollectedAtUtc { get; init; }
    public required string OsDescription { get; init; }
    public required string OsArchitecture { get; init; }
    public required string MachineName { get; init; }
    public required string UserName { get; init; }
    public required string UptimeFormatted { get; init; }
    public required int ProcessorCount { get; init; }
    public required string DotNetVersion { get; init; }
    public required IReadOnlyList<DriveSummary> Drives { get; init; }
    public required IReadOnlyList<AdapterSummary> Adapters { get; init; }
    public required IReadOnlyList<string> DnsServers { get; init; }
    public string? ActiveProxy { get; init; }
}

public sealed record MaskingOptions
{
    public bool MaskUserName { get; init; } = true;
    public bool MaskMachineName { get; init; } = true;
    public bool MaskPrivateIps { get; init; } = true;
    public bool MaskMacAddresses { get; init; } = true;
}

public sealed record QuickActionInfo(
    string Id,
    string NameEn,
    string NameTr,
    string CommandPreview,
    string DescriptionEn,
    string DescriptionTr,
    bool RequiresAdmin);

public sealed record ActionRunResult(string ActionId, bool Success, int ExitCode, string Output);
