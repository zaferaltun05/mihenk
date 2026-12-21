namespace BatteryScope.Core.Models;

public enum BatteryHealthGrade
{
    Excellent,
    Good,
    Fair,
    Degraded,
    Critical,
    Unknown
}

public enum BatteryLanguage
{
    En,
    Tr
}

public sealed record BatterySnapshot
{
    public required bool IsPresent { get; init; }
    public required DateTimeOffset SampledAtUtc { get; init; }
    public string? DeviceName { get; init; }
    public string? Manufacturer { get; init; }
    public string? Chemistry { get; init; }
    public int? DesignCapacityMwh { get; init; }
    public int? FullChargeCapacityMwh { get; init; }
    public int? RemainingCapacityMwh { get; init; }
    public double? ChargePercent { get; init; }
    public int? CycleCount { get; init; }
    public int? PowerRateMw { get; init; } // Positive = charging, Negative = discharging, 0 = idle
    public int? VoltageMv { get; init; }
    public bool IsCharging { get; init; }
    public bool IsDischarging { get; init; }
    public bool IsAcOnline { get; init; }
}

public sealed record CapacityHistoryPoint(string PeriodLabel, int FullChargeMwh, int DesignCapacityMwh);

public sealed record BatteryAssessment
{
    public required BatterySnapshot Snapshot { get; init; }
    public double? HealthPercent { get; init; }
    public double? WearPercent { get; init; }
    public int? EstimatedMinutesRemaining { get; init; }
    public required BatteryHealthGrade Grade { get; init; }
    public required string GradeLabel { get; init; }
    public required string PowerStateLabel { get; init; }
    public required string Summary { get; init; }
    public required IReadOnlyList<string> Insights { get; init; }
}
