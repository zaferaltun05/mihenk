using InternetEvidence.Core.Models;
using InternetEvidence.Core.Stats;

namespace InternetEvidence.Core.Tests;

public class StatsTests
{
    [Fact]
    public void Empty_accumulator_reports_nulls_not_zeros()
    {
        var s = new StatsAccumulator(keepRtts: true).ToTargetStats(1);
        Assert.Equal(0, s.Sent);
        Assert.Null(s.LossPct);
        Assert.Null(s.RttAvgMs);
        Assert.Null(s.RttP95Ms);
        Assert.Null(s.JitterMs);
    }

    [Fact]
    public void Loss_is_failed_over_sent()
    {
        var a = new StatsAccumulator();
        a.Add(true, 10);
        a.Add(false, null);
        a.Add(true, 12);
        Assert.Equal(3, a.Sent);
        Assert.Equal(2, a.Received);
        Assert.Equal(33.33, a.LossPct);
    }

    [Fact]
    public void Jitter_is_mean_absolute_difference_of_consecutive_successes()
    {
        var a = new StatsAccumulator();
        foreach (var rtt in new double[] { 10, 14, 11, 11 }) a.Add(true, rtt);
        // |14-10| + |11-14| + |11-11| = 7 over 3 pairs
        Assert.Equal(2.3, a.Jitter);
    }

    [Fact]
    public void Jitter_pairs_skip_failures_but_not_across_gaps()
    {
        var a = new StatsAccumulator();
        a.Add(true, 10);
        a.Add(false, null);   // failure in between: 10 and 20 are still consecutive successes
        a.Add(true, 20);
        a.Break();            // gap: 20 and 100 must not be paired
        a.Add(true, 100);
        Assert.Equal(10, a.Jitter);
    }

    [Fact]
    public void Jitter_needs_two_successes()
    {
        var a = new StatsAccumulator();
        a.Add(true, 10);
        a.Add(false, null);
        Assert.Null(a.Jitter);
    }

    [Fact]
    public void P95_uses_nearest_rank()
    {
        var a = new StatsAccumulator(keepRtts: true);
        for (var i = 1; i <= 20; i++) a.Add(true, i);
        // ceil(0.95 * 20) = 19th value
        Assert.Equal(19, a.P95);
        Assert.Equal(1, a.Min);
        Assert.Equal(20, a.Max);
        Assert.Equal(10.5, a.Avg);
    }

    [Fact]
    public void Live_window_drops_samples_older_than_window()
    {
        var w = new LiveWindow(windowMs: 10_000);
        w.Add(ProbeResult.Success(1, 0, 50));
        w.Add(ProbeResult.Success(1, 5_000, 10));
        w.Add(ProbeResult.Failure(1, 12_000, ProbeError.Timeout));
        var s = w.Get(1);
        Assert.Equal(2, s.Sent);          // sample at 0 dropped
        Assert.Equal(50, s.LossPct);
        Assert.Equal(10, s.RttAvgMs);
        Assert.Equal(WindowStats.Empty, w.Get(99));
    }
}
