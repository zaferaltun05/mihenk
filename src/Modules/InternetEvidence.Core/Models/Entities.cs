using System.Text.Json.Serialization;

namespace InternetEvidence.Core.Models;

// API shapes. Keep in sync with docs/DATA-MODEL.md and wwwroot/contract/types.js.

public sealed record Target
{
    public required long Id { get; init; }
    public required TargetKind Kind { get; init; }
    public required string Label { get; init; }
    public string? Host { get; init; }
    public string? DnsQueryName { get; init; }
    public TargetRole Role { get; init; }
    public string? ResolvedAddress { get; init; }
    public bool Enabled { get; init; } = true;
    public bool Builtin { get; init; }
}

public sealed record TargetInput
{
    public TargetKind Kind { get; init; }
    public string Label { get; init; } = "";
    public string Host { get; init; } = "";
    public string? DnsQueryName { get; init; }
}

public sealed record TargetPatch
{
    public string? Label { get; init; }
    public bool? Enabled { get; init; }
    public string? Host { get; init; }
    public string? DnsQueryName { get; init; }
}

public sealed record ProbeResult
{
    public required long TargetId { get; init; }
    public required long Ts { get; init; }
    public required bool Ok { get; init; }
    public double? RttMs { get; init; }
    public ProbeError? Error { get; init; }
    /// <summary>Address actually probed (not serialized to the UI).</summary>
    [JsonIgnore] public string? Address { get; init; }

    public static ProbeResult Success(long targetId, long ts, double rttMs, string? address = null) =>
        new() { TargetId = targetId, Ts = ts, Ok = true, RttMs = Math.Round(rttMs, 1, MidpointRounding.AwayFromZero), Address = address };

    public static ProbeResult Failure(long targetId, long ts, ProbeError error, string? address = null) =>
        new() { TargetId = targetId, Ts = ts, Ok = false, Error = error, Address = address };
}

public sealed record WindowStats(int Sent, int Received, double? LossPct, double? RttAvgMs, double? JitterMs)
{
    public static readonly WindowStats Empty = new(0, 0, null, null, null);
}

public sealed record LiveTarget
{
    public required long TargetId { get; init; }
    public required bool Ok { get; init; }
    public double? RttMs { get; init; }
    public ProbeError? Error { get; init; }
    public required WindowStats Window { get; init; }
}

public sealed record GatewayInfo(GatewayStatus Status, string? Address);

public sealed record LiveStatus
{
    public long? Ts { get; init; }
    public bool Paused { get; init; }
    public int IntervalSec { get; init; }
    public ConnectionState State { get; init; } = ConnectionState.Unknown;
    public GatewayInfo Gateway { get; init; } = new(GatewayStatus.Unknown, null);
    public bool NetworkAvailable { get; init; }
    public Outage? CurrentOutage { get; init; }
    public IReadOnlyList<LiveTarget> Targets { get; init; } = [];
}

public sealed record TargetStats
{
    public required long TargetId { get; init; }
    public int Sent { get; init; }
    public int Received { get; init; }
    public double? LossPct { get; init; }
    public double? RttMinMs { get; init; }
    public double? RttAvgMs { get; init; }
    public double? RttMaxMs { get; init; }
    public double? RttP95Ms { get; init; }
    public double? JitterMs { get; init; }
}

public sealed record Summary
{
    public long From { get; init; }
    public long To { get; init; }
    public long MeasuredMs { get; init; }
    public long GapMs { get; init; }
    public double? UptimePct { get; init; }
    public int OutageCount { get; init; }
    public long OutageTotalMs { get; init; }
    public long LongestOutageMs { get; init; }
    public IReadOnlyDictionary<string, long> StateMs { get; init; } = new Dictionary<string, long>();
    public IReadOnlyList<TargetStats> Targets { get; init; } = [];
}

public sealed record SeriesPoint
{
    public long T { get; init; }
    public int Sent { get; init; }
    public int Received { get; init; }
    public double? LossPct { get; init; }
    public double? RttAvgMs { get; init; }
    public double? RttMaxMs { get; init; }
    public double? JitterMs { get; init; }
}

public sealed record TargetSeries(long TargetId, IReadOnlyList<SeriesPoint> Points);

public sealed record SeriesResult(int BucketSec, IReadOnlyList<TargetSeries> Series);

public sealed record OutageCycles
{
    [JsonPropertyName("internet_down")] public int InternetDown { get; init; }
    [JsonPropertyName("local_down")] public int LocalDown { get; init; }
    [JsonPropertyName("no_network")] public int NoNetwork { get; init; }
}

public sealed record Outage
{
    public long Id { get; init; }
    public OutageKind Kind { get; init; }
    public long StartTs { get; init; }
    public long? EndTs { get; init; }
    public long DurationMs { get; init; }
    public bool Ongoing { get; init; }
    public bool EndConfirmed { get; init; } = true;
    /// <summary>ok | fail | unknown | mixed</summary>
    public string GatewayStatus { get; init; } = "unknown";
    public OutageCycles Cycles { get; init; } = new();
    public int IntervalSec { get; init; }
}

public sealed record Gap(long Id, long StartTs, long EndTs, GapReason Reason);

public sealed record AppInfo
{
    public required string Name { get; init; }
    public required string Version { get; init; }
    public bool Portable { get; init; }
    public required string DataDir { get; init; }
    public required string OsVersion { get; init; }
    public required string WebView2Version { get; init; }
    public required string ResolvedLanguage { get; init; }
    public required string RepositoryUrl { get; init; }
}

public sealed record HistoryUsage(long DbSizeBytes, long SampleCount, long OutageCount, long? OldestTs, long? NewestTs);

public sealed record DeleteResult(long DeletedSamples, long DeletedOutages);
