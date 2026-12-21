using InternetEvidence.Core.Models;
using InternetEvidence.Core.Monitoring;

namespace InternetEvidence.Core.Tests;

public class OutageDetectorTests
{
    private const int Interval = 5;
    private const ConnectionState Up = ConnectionState.Online;
    private const ConnectionState Down = ConnectionState.InternetDown;

    private static List<OutageTransition> Run(OutageDetector d, params ConnectionState[] states) =>
        states.Select((s, i) => d.Process(i * 5000L, s, GatewayStatus.Ok, Interval)).ToList();

    [Fact]
    public void Single_down_cycle_below_threshold_is_not_an_outage()
    {
        var t = Run(new OutageDetector(2), Up, Down, Up, Up);
        Assert.All(t, x => Assert.Equal(OutageTransitionKind.None, x.Kind));
    }

    [Fact]
    public void Outage_starts_at_first_down_cycle_and_ends_at_first_up_cycle()
    {
        var t = Run(new OutageDetector(2), Up, Down, Down, Down, Up);
        Assert.Equal(OutageTransitionKind.None, t[1].Kind);
        Assert.Equal(OutageTransitionKind.Started, t[2].Kind);
        Assert.Equal(5000, t[2].Outage!.StartTs);
        Assert.True(t[2].Outage!.Ongoing);
        Assert.Equal(OutageTransitionKind.Updated, t[3].Kind);

        var ended = t[4];
        Assert.Equal(OutageTransitionKind.Ended, ended.Kind);
        Assert.Equal(5000, ended.Outage!.StartTs);
        Assert.Equal(20000, ended.Outage.EndTs);
        Assert.Equal(15000, ended.Outage.DurationMs);
        Assert.False(ended.Outage.Ongoing);
        Assert.True(ended.Outage.EndConfirmed);
        Assert.Equal(3, ended.Outage.Cycles.InternetDown);
        Assert.Equal(OutageKind.Internet, ended.Outage.Kind);
    }

    [Fact]
    public void Threshold_of_one_confirms_immediately()
    {
        var t = Run(new OutageDetector(1), Down, Up);
        Assert.Equal(OutageTransitionKind.Started, t[0].Kind);
        Assert.Equal(OutageTransitionKind.Ended, t[1].Kind);
    }

    [Fact]
    public void Degraded_and_dns_down_are_not_down_states()
    {
        var t = Run(new OutageDetector(1), ConnectionState.Degraded, ConnectionState.DnsDown, ConnectionState.Unknown);
        Assert.All(t, x => Assert.Equal(OutageTransitionKind.None, x.Kind));
    }

    [Fact]
    public void Kind_follows_majority_of_down_cycles_and_gateway_mixed_is_reported()
    {
        var d = new OutageDetector(1);
        d.Process(0, ConnectionState.LocalDown, GatewayStatus.Fail, Interval);
        d.Process(5000, ConnectionState.LocalDown, GatewayStatus.Fail, Interval);
        d.Process(10000, ConnectionState.InternetDown, GatewayStatus.Ok, Interval);
        var end = d.Process(15000, Up, GatewayStatus.Ok, Interval);
        Assert.Equal(OutageKind.Local, end.Outage!.Kind);
        Assert.Equal("mixed", end.Outage.GatewayStatus);
        Assert.Equal(2, end.Outage.Cycles.LocalDown);
        Assert.Equal(1, end.Outage.Cycles.InternetDown);
    }

    [Fact]
    public void Gap_during_outage_closes_it_unconfirmed_at_last_down_plus_interval()
    {
        var d = new OutageDetector(2);
        Run(d, Down, Down, Down);         // last down at 10000
        var closed = d.CloseForGap();
        Assert.NotNull(closed);
        Assert.Equal(0, closed!.StartTs);
        Assert.Equal(15000, closed.EndTs);
        Assert.False(closed.EndConfirmed);
        Assert.False(d.HasOngoing);
    }

    [Fact]
    public void Gap_discards_unconfirmed_run()
    {
        var d = new OutageDetector(3);
        Run(d, Down, Down);
        Assert.Null(d.CloseForGap());
        // after the gap a new run starts from scratch
        Assert.Equal(OutageTransitionKind.None, d.Process(100_000, Down, GatewayStatus.Ok, Interval).Kind);
    }

    [Fact]
    public void Assigned_id_is_kept()
    {
        var d = new OutageDetector(1);
        d.Process(0, Down, GatewayStatus.Ok, Interval);
        d.AssignId(42);
        Assert.Equal(42, d.Current(3000)!.Id);
        Assert.Equal(3000, d.Current(3000)!.DurationMs);
    }

    [Theory]
    [InlineData(5, 15_000, 20_000)]   // 3 x interval
    [InlineData(1, 11_000, 12_000)]   // interval + 10 s
    public void Gap_threshold(int interval, long notGap, long gap)
    {
        Assert.Null(GapDetector.Between(0, interval, notGap));
        var g = GapDetector.Between(0, interval, gap);
        Assert.NotNull(g);
        Assert.Equal(interval * 1000L, g!.Value.Start);
        Assert.Equal(gap, g.Value.End);
    }
}
