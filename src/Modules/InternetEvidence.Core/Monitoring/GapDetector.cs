namespace InternetEvidence.Core.Monitoring;

/// <summary>Implements MEASUREMENT-METHOD §5 (monitoring gaps).</summary>
public static class GapDetector
{
    /// <summary>Largest allowed distance between two consecutive cycle timestamps.</summary>
    public static long ThresholdMs(int intervalSec) =>
        Math.Max(3L * intervalSec * 1000, intervalSec * 1000L + 10_000);

    /// <summary>
    /// Returns the gap between the previous cycle and the next one, or null when they are close
    /// enough. The previous cycle is considered to cover its own interval.
    /// </summary>
    public static (long Start, long End)? Between(long previousCycleTs, int previousIntervalSec, long nextCycleTs)
    {
        if (nextCycleTs - previousCycleTs <= ThresholdMs(previousIntervalSec)) return null;
        var start = previousCycleTs + previousIntervalSec * 1000L;
        return start < nextCycleTs ? (start, nextCycleTs) : null;
    }
}
