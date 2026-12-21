using InternetEvidence.Core.Models;
using InternetEvidence.Core.Settings;
using InternetEvidence.Core.Storage;

namespace InternetEvidence.Core.Reports;

public sealed record ReportModel
{
    public required long From { get; init; }
    public required long To { get; init; }
    public required long GeneratedAt { get; init; }
    public required string AppVersion { get; init; }
    public required AppSettings Settings { get; init; }
    public required Summary Summary { get; init; }
    public required IReadOnlyList<Target> Targets { get; init; }
    public required SeriesResult Series { get; init; }
    public required IReadOnlyList<Outage> Outages { get; init; }
    public required int OutageTotal { get; init; }
    public required IReadOnlyList<Gap> Gaps { get; init; }
}

public sealed class ReportModelBuilder(
    SummaryBuilder summaries,
    MeasurementRepository measurements,
    EventRepository events,
    Func<IReadOnlyList<Target>> targets)
{
    public const int MaxOutageRows = 200;

    /// <summary>Chooses a chart bucket so that the chart has roughly 50–400 points.</summary>
    public static int ChooseBucket(long spanMs) => spanMs switch
    {
        <= 2 * 3600_000L => 60,
        <= 86_400_000L => 300,
        <= 3 * 86_400_000L => 900,
        <= 14 * 86_400_000L => 3600,
        <= 90 * 86_400_000L => 21600,
        _ => 86400,
    };

    public ReportModel Build(long from, long to, long now, AppSettings settings, string version, TimeZoneInfo tz)
    {
        MeasurementRepository.ValidateRange(from, to);
        var all = targets();
        var ids = all.Select(t => t.Id).ToList();
        var summary = summaries.Build(from, to, now, ids);
        var gaps = events.ListGaps(from, to);
        var internetIds = all.Where(t => t.Enabled && t.Role == TargetRole.Internet).Select(t => t.Id).ToList();
        var series = measurements.Series(from, to, ChooseBucket(to - from), internetIds, gaps, tz.GetUtcOffset(DateTimeOffset.FromUnixTimeMilliseconds(from)));
        var (total, outages) = events.ListOutages(from, to, now, MaxOutageRows);
        var measuredIds = summary.Targets.Where(t => t.Sent > 0).Select(t => t.TargetId).ToHashSet();

        return new ReportModel
        {
            From = from,
            To = to,
            GeneratedAt = now,
            AppVersion = version,
            Settings = settings,
            Summary = summary,
            Targets = all.Where(t => measuredIds.Contains(t.Id)).ToList(),
            Series = series,
            Outages = outages,
            OutageTotal = total,
            Gaps = gaps,
        };
    }
}
