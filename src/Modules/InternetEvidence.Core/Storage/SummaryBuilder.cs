using InternetEvidence.Core.Models;
using InternetEvidence.Core.Stats;

namespace InternetEvidence.Core.Storage;

/// <summary>Builds <see cref="Summary"/> for a range (MEASUREMENT-METHOD §6).</summary>
public sealed class SummaryBuilder(MeasurementRepository measurements, EventRepository events)
{
    public Summary Build(long from, long to, long now, IEnumerable<long> targetIds)
    {
        MeasurementRepository.ValidateRange(from, to);

        var stateMs = measurements.StateDurations(from, to);
        var measuredMs = stateMs.Values.Sum();
        var gaps = events.ListGaps(from, to);
        var gapMs = gaps.Sum(g => Clip(g.StartTs, g.EndTs, from, to));

        var (_, outages) = events.ListOutages(from, to, now);
        var clipped = outages.Select(o => Clip(o.StartTs, o.EndTs ?? now, from, to)).ToList();
        var outageTotal = clipped.Sum();

        double? uptime = measuredMs > 0
            ? StatsAccumulator.Round2(Math.Clamp((measuredMs - outageTotal) * 100.0 / measuredMs, 0, 100))
            : null;

        return new Summary
        {
            From = from,
            To = to,
            MeasuredMs = measuredMs,
            GapMs = gapMs,
            UptimePct = uptime,
            OutageCount = outages.Count,
            OutageTotalMs = outageTotal,
            LongestOutageMs = clipped.Count > 0 ? clipped.Max() : 0,
            StateMs = stateMs.ToDictionary(kv => Storage.Codes.ToCode(kv.Key), kv => kv.Value),
            Targets = measurements.TargetStatistics(from, to, targetIds, gaps),
        };
    }

    private static long Clip(long start, long end, long from, long to) => Math.Max(0, Math.Min(end, to) - Math.Max(start, from));
}
