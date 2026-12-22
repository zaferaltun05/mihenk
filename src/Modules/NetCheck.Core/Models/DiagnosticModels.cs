namespace NetCheck.Core.Models;

public enum CheckStatus
{
    Pass,
    Warn,
    Fail,
    Skipped,
    Unknown
}

public enum DiagnosticLanguage
{
    En,
    Tr
}

public sealed record DiagnosticOptions
{
    public string TargetHost { get; init; } = "example.com";
    public int TcpPort { get; init; } = 443;
    public int TimeoutMs { get; init; } = 3000;
    public int PingCount { get; init; } = 4;
    public int MaxHops { get; init; } = 30;
    public bool QuickMode { get; init; } = false;
    public bool RedactSensitive { get; init; } = false;
    public DiagnosticLanguage Language { get; init; } = DiagnosticLanguage.En;
}

public sealed record CheckDetail(string Key, string Value);

public sealed record CheckResult
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required CheckStatus Status { get; init; }
    public required string Summary { get; init; }
    public double DurationMs { get; init; }
    public IReadOnlyList<CheckDetail> Details { get; init; } = [];
    public string? ProbableCause { get; init; }
    public string? SuggestedAction { get; init; }
    public Dictionary<string, object?> Metrics { get; init; } = [];
}

public sealed record DiagnosticVerdict
{
    public required string Code { get; init; }
    public required CheckStatus OverallStatus { get; init; }
    public required string Headline { get; init; }
    public required string Explanation { get; init; }
    public required IReadOnlyList<string> NextSteps { get; init; }
}

public sealed record DiagnosticReport
{
    public required string ToolVersion { get; init; }
    public required DateTimeOffset GeneratedAtUtc { get; init; }
    public required string OperatingSystem { get; init; }
    public required string TargetHost { get; init; }
    public required int TcpPort { get; init; }
    public required bool Redacted { get; init; }
    public required string Language { get; init; }
    public required double TotalDurationMs { get; init; }
    public required DiagnosticVerdict Verdict { get; init; }
    public required IReadOnlyList<CheckResult> Checks { get; init; }
}
