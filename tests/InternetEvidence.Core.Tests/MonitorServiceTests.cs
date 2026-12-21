using System.Net;
using InternetEvidence.Core.Models;
using InternetEvidence.Core.Monitoring;
using InternetEvidence.Core.Probes;
using InternetEvidence.Core.Settings;
using InternetEvidence.Core.Storage;

namespace InternetEvidence.Core.Tests;

public class MonitorServiceTests : IDisposable
{
    private sealed class FakeNet : INetworkInfo
    {
        public NetworkSnapshot Snapshot = new(true, IPAddress.Parse("192.168.0.1"), [IPAddress.Parse("192.168.0.1")]);
        public NetworkSnapshot GetSnapshot() => Snapshot;
    }

    /// <summary>Internet and gateway reachability switchable per test.</summary>
    private sealed class World : IPinger, IDnsTransport
    {
        public bool Internet = true;
        public bool Gateway = true;
        public HashSet<string> Down = [];

        public Task<PingOutcome> PingAsync(IPAddress a, int t, CancellationToken ct)
        {
            var local = AddressClassifier.IsLocal(a);
            var up = (local ? Gateway : Internet) && !Down.Contains(a.ToString());
            return Task.FromResult(up ? new PingOutcome(true, local ? 1 : 15, null) : new PingOutcome(false, null, ProbeError.Timeout));
        }

        public Task<DnsOutcome> QueryAsync(IPEndPoint s, byte[] q, int t, CancellationToken ct)
        {
            var local = AddressClassifier.IsLocal(s.Address);
            // The router's DNS answers from cache even when the internet is down.
            if (!(local ? Gateway : Internet)) return Task.FromResult(new DnsOutcome(null, null, ProbeError.Timeout));
            var r = (byte[])q.Clone();
            r[2] = 0x81; r[3] = 0x80;
            return Task.FromResult(new DnsOutcome(r, 20, null));
        }
    }

    private readonly TempDb _t = new();
    private readonly FakeNet _net = new();
    private readonly World _world = new();
    private readonly MonitorService _m;
    private readonly EventRepository _events;
    private readonly List<string> _log = [];
    private long _now;

    public MonitorServiceTests()
    {
        var db = _t.Db;
        var rollups = new RollupRepository(db);
        _events = new EventRepository(db);
        var deps = new MonitorDependencies(_net, new ProbeRunner(_world, _world, new HostResolver()), new TargetRepository(db),
            new MeasurementRepository(db, rollups), _events, rollups, new HistoryRepository(db), () => _now);
        _m = new MonitorService(deps, AppSettings.Default);
        _m.OutageStarted += o => _log.Add($"start {o.StartTs}");
        _m.OutageEnded += o => _log.Add($"end {o.EndTs} {(o.EndConfirmed ? "confirmed" : "unconfirmed")}");
        _m.Initialize();
    }

    public void Dispose() => _t.Dispose();

    private async Task Cycles(int count)
    {
        for (var i = 0; i < count; i++)
        {
            await _m.RunCycleAsync(_now);
            _now += 5000;
        }
    }

    [Fact]
    public async Task Healthy_connection_is_online_with_live_stats()
    {
        await Cycles(3);
        var s = _m.Status;
        Assert.Equal(ConnectionState.Online, s.State);
        Assert.Equal(GatewayStatus.Ok, s.Gateway.Status);
        Assert.Equal(7, s.Targets.Count);
        Assert.All(s.Targets, t => Assert.Equal(3, t.Window.Sent));
        Assert.Empty(_log);
        var sys = _m.ListTargets().Single(t => t.Id == 5);
        Assert.Equal("192.168.0.1", sys.ResolvedAddress);
        Assert.Equal(TargetRole.Local, sys.Role);
    }

    [Fact]
    public async Task Single_failing_target_is_degraded_not_an_outage()
    {
        _world.Down.Add("8.8.8.8");
        await Cycles(5);
        Assert.Equal(ConnectionState.Degraded, _m.Status.State);
        Assert.Empty(_log);
    }

    [Fact]
    public async Task Internet_outage_is_detected_stored_and_closed()
    {
        await Cycles(2);                    // 0, 5000
        _world.Internet = false;
        await Cycles(4);                    // 10000..25000 down
        Assert.Equal(ConnectionState.InternetDown, _m.Status.State);
        Assert.NotNull(_m.Status.CurrentOutage);
        _world.Internet = true;
        await Cycles(1);                    // 30000 up

        Assert.Equal(["start 10000", "end 30000 confirmed"], _log);
        var o = Assert.Single(_events.ListOutages(0, 100_000, _now).Items);
        Assert.Equal(OutageKind.Internet, o.Kind);
        Assert.Equal(20000, o.DurationMs);
        Assert.Equal("ok", o.GatewayStatus);
        Assert.Equal(4, o.Cycles.InternetDown);
    }

    [Fact]
    public async Task Gateway_failure_after_verification_is_a_local_outage()
    {
        await Cycles(1);
        _world.Internet = false;
        _world.Gateway = false;
        await Cycles(3);
        Assert.Equal(ConnectionState.LocalDown, _m.Status.State);
        Assert.Equal(OutageKind.Local, _m.Status.CurrentOutage!.Kind);
    }

    [Fact]
    public async Task Pause_closes_outage_unconfirmed_and_records_a_paused_gap()
    {
        _world.Internet = false;
        await Cycles(3);                    // outage confirmed at 5000, last down 10000
        await _m.SetPausedAsync(true);
        Assert.True(_m.Status.Paused);
        Assert.Equal("end 15000 unconfirmed", _log.Last());

        _now += 60_000;
        await _m.RunCycleAsync(_now);       // ignored while paused
        await _m.SetPausedAsync(false);
        _world.Internet = true;
        await Cycles(1);

        var gap = Assert.Single(_events.ListGaps(0, _now + 1));
        Assert.Equal(GapReason.Paused, gap.Reason);
        Assert.Equal(15000, gap.StartTs);
    }

    [Fact]
    public async Task Restart_records_app_not_running_gap()
    {
        await Cycles(2);
        _m.Initialize();                    // simulates a new app start
        _now += 3600_000;
        await Cycles(1);
        Assert.Equal(GapReason.AppNotRunning, Assert.Single(_events.ListGaps(0, _now)).Reason);
    }

    [Fact]
    public async Task No_network_state_when_adapter_is_down()
    {
        _net.Snapshot = NetworkSnapshot.None;
        await Cycles(3);
        Assert.Equal(ConnectionState.NoNetwork, _m.Status.State);
        Assert.Equal(OutageKind.NoNetwork, _m.Status.CurrentOutage!.Kind);
    }

    [Fact]
    public async Task Loop_runs_cycles_in_real_time()
    {
        var deps = new MonitorDependencies(_net, new ProbeRunner(_world, _world, new HostResolver()), new TargetRepository(_t.Db),
            new MeasurementRepository(_t.Db, new RollupRepository(_t.Db)), _events, new RollupRepository(_t.Db), new HistoryRepository(_t.Db),
            () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        await using var m = new MonitorService(deps, AppSettings.Default with { IntervalSec = 1, TimeoutMs = 500 });
        m.Initialize();
        var count = 0;
        m.StatusChanged += _ => Interlocked.Increment(ref count);
        m.Start();
        await Task.Delay(2500);
        await m.StopAsync();
        Assert.InRange(count, 2, 4);
    }
}
