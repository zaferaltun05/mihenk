using InternetEvidence.Core.Models;
using InternetEvidence.Core.Probes;
using InternetEvidence.Core.Settings;
using InternetEvidence.Core.Stats;
using InternetEvidence.Core.Storage;

namespace InternetEvidence.Core.Monitoring;

/// <summary>Everything the monitor needs; grouped so the app and tests wire it the same way.</summary>
public sealed record MonitorDependencies(
    INetworkInfo Network,
    ProbeRunner Probes,
    TargetRepository Targets,
    MeasurementRepository Measurements,
    EventRepository Events,
    RollupRepository Rollups,
    HistoryRepository History,
    Func<long> Clock);

/// <summary>
/// Runs measurement cycles at a fixed rate and turns them into stored samples, connection
/// states, outages and gaps (MEASUREMENT-METHOD). Thread-safe: public methods may be called
/// from any thread; cycles never overlap.
/// </summary>
public sealed class MonitorService : IAsyncDisposable
{
    private const long RetentionCheckMs = 3600_000;

    private readonly MonitorDependencies _d;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly GatewayVerifier _verifier = new();
    private readonly LiveWindow _window = new();
    private readonly OutageDetector _detector;
    private readonly Dictionary<long, string?> _lastAddress = [];

    private AppSettings _settings;
    private IReadOnlyList<Target> _enabled = [];
    private LastCycle? _last;
    private GapReason? _pendingGapReason;
    private bool _paused;
    private bool _suspended;
    private long _lastRetentionCheck;
    private LiveStatus _status;
    private CancellationTokenSource? _loopCts;
    private Task? _loop;

    public event Action<LiveStatus>? StatusChanged;
    public event Action<Outage>? OutageStarted;
    public event Action<Outage>? OutageEnded;

    public MonitorService(MonitorDependencies deps, AppSettings settings)
    {
        _d = deps;
        _settings = settings;
        _detector = new OutageDetector(settings.OutageConfirmCycles);
        _status = new LiveStatus { IntervalSec = settings.IntervalSec };
    }

    public LiveStatus Status => _status;
    public bool Paused => _paused;

    /// <summary>
    /// Prepares state from the database: closes outages left open by a crash and remembers the
    /// last cycle so the time the app was not running becomes a gap.
    /// </summary>
    public void Initialize()
    {
        _d.Events.CloseDanglingOutages();
        _last = _d.Measurements.GetLastCycle();
        _pendingGapReason = GapReason.AppNotRunning;
        ReloadTargets();
    }

    public void Start()
    {
        if (_loop is not null) return;
        _loopCts = new CancellationTokenSource();
        _loop = Task.Run(() => LoopAsync(_loopCts.Token));
    }

    /// <summary>Stops the loop. An ongoing outage is closed as unconfirmed (monitoring stopped).</summary>
    public async Task StopAsync()
    {
        if (_loopCts is null) return;
        await _loopCts.CancelAsync().ConfigureAwait(false);
        try { if (_loop is not null) await _loop.ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        _loop = null;
        _loopCts.Dispose();
        _loopCts = null;
        await WithGate(() => CloseOutageForGap()).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    public Task SetPausedAsync(bool paused) => WithGate(() =>
    {
        if (_paused == paused) return;
        _paused = paused;
        if (paused) StopMeasuring(GapReason.Paused);
        _status = _status with { Paused = paused };
        StatusChanged?.Invoke(_status);
    });

    /// <summary>System is going to sleep / hibernate.</summary>
    public Task SuspendAsync() => WithGate(() =>
    {
        _suspended = true;
        StopMeasuring(GapReason.Sleep);
    });

    public Task ResumeAsync() => WithGate(() => _suspended = false);

    public Task ApplySettingsAsync(AppSettings settings) => WithGate(() =>
    {
        _settings = settings;
        _detector.ConfirmCycles = settings.OutageConfirmCycles;
        _status = _status with { IntervalSec = settings.IntervalSec };
    });

    /// <summary>Call after targets were added, changed or removed.</summary>
    public Task TargetsChangedAsync() => WithGate(ReloadTargets);

    /// <summary>Targets enriched with the address and role observed in the latest cycle.</summary>
    public IReadOnlyList<Target> ListTargets()
    {
        var list = _d.Targets.List();
        lock (_lastAddress)
        {
            return list.Select(t =>
            {
                if (!_lastAddress.TryGetValue(t.Id, out var addr) || addr is null) return t;
                var role = t.Kind == TargetKind.Gateway ? TargetRole.Local
                    : System.Net.IPAddress.TryParse(addr, out var ip) ? AddressClassifier.RoleOf(ip) : t.Role;
                return t with { ResolvedAddress = addr, Role = role };
            }).ToList();
        }
    }

    /// <summary>Runs exactly one cycle with the given timestamp (used by the loop and by tests).</summary>
    public async Task RunCycleAsync(long ts, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_paused || _suspended) return;
            await RunCycleCoreAsync(ts, ct).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        long next = _d.Clock();
        while (!ct.IsCancellationRequested)
        {
            var now = _d.Clock();
            if (next > now) await Task.Delay(TimeSpan.FromMilliseconds(next - now), ct).ConfigureAwait(false);
            var ts = next;
            try
            {
                await RunCycleAsync(ts, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // A failing cycle (e.g. database locked by antivirus) must not stop monitoring.
                System.Diagnostics.Trace.TraceError($"Cycle failed: {ex}");
            }
            var intervalMs = _settings.IntervalSec * 1000L;
            next = ts + intervalMs;
            // Fell behind (stall or slow disk): skip missed ticks instead of bursting; a gap is recorded.
            if (next < _d.Clock()) next = _d.Clock();
        }
    }

    private async Task RunCycleCoreAsync(long ts, CancellationToken ct)
    {
        var interval = _settings.IntervalSec;

        if (_last is { } last && GapDetector.Between(last.Ts, last.IntervalMs / 1000, ts) is { } gap)
        {
            CloseOutageForGap();
            _d.Events.InsertGap(gap.Start, gap.End, _pendingGapReason ?? GapReason.Stall);
            _window.Clear();
        }
        _pendingGapReason = null;

        var net = _d.Network.GetSnapshot();
        var samples = await _d.Probes.RunAsync(_enabled, net, ts, _settings.TimeoutMs, ct).ConfigureAwait(false);

        var gwSample = samples.FirstOrDefault(s => s.Target.Kind == TargetKind.Gateway);
        var gwStatus = _verifier.Evaluate(net.Gateway?.ToString(), gwSample?.Result.Ok);
        var state = StateClassifier.Classify(
            net.NetworkAvailable, gwStatus,
            samples.Select(s => new ClassifiedSample(s.Target.Kind, s.Role, s.Result.Ok)).ToList());

        _d.Measurements.WriteCycle(new CycleRecord(ts, state, gwStatus, interval * 1000, samples.Select(s => s.Result).ToList()));
        _last = new LastCycle(ts, interval * 1000);

        HandleOutage(_detector.Process(ts, state, gwStatus, interval));

        lock (_lastAddress)
            foreach (var s in samples) _lastAddress[s.Target.Id] = s.Result.Address ?? _lastAddress.GetValueOrDefault(s.Target.Id);
        foreach (var s in samples) _window.Add(s.Result);

        _status = new LiveStatus
        {
            Ts = ts,
            Paused = false,
            IntervalSec = interval,
            State = state,
            Gateway = new GatewayInfo(gwStatus, net.Gateway?.ToString()),
            NetworkAvailable = net.NetworkAvailable,
            CurrentOutage = _detector.Current(ts),
            Targets = samples.Select(s => new LiveTarget
            {
                TargetId = s.Target.Id,
                Ok = s.Result.Ok,
                RttMs = s.Result.RttMs,
                Error = s.Result.Error,
                Window = _window.Get(s.Target.Id),
            }).ToList(),
        };
        StatusChanged?.Invoke(_status);

        RunMaintenance(ts);
    }

    private void HandleOutage(OutageTransition t)
    {
        switch (t.Kind)
        {
            case OutageTransitionKind.Started:
                var id = _d.Events.InsertOutage(t.Outage!);
                _detector.AssignId(id);
                OutageStarted?.Invoke(t.Outage! with { Id = id });
                break;
            case OutageTransitionKind.Updated:
                _d.Events.UpdateOutage(t.Outage!);
                break;
            case OutageTransitionKind.Ended:
                _d.Events.UpdateOutage(t.Outage!);
                OutageEnded?.Invoke(t.Outage!);
                break;
        }
    }

    private void CloseOutageForGap()
    {
        if (_detector.CloseForGap() is { } closed)
        {
            _d.Events.UpdateOutage(closed);
            OutageEnded?.Invoke(closed);
        }
    }

    private void StopMeasuring(GapReason reason)
    {
        CloseOutageForGap();
        _pendingGapReason = reason;
        _window.Clear();
    }

    private void RunMaintenance(long now)
    {
        _d.Rollups.CatchUp(now, _d.Targets.AllById().Keys, (f, t) => new GapIndex(_d.Events.ListGaps(f, t)));
        if (now - _lastRetentionCheck < RetentionCheckMs) return;
        _lastRetentionCheck = now;
        if (_settings.RetentionDays > 0)
            _d.History.Delete(now - _settings.RetentionDays * 86_400_000L, vacuum: false);
    }

    private void ReloadTargets()
    {
        _enabled = _d.Targets.List(includeDisabled: false);
        var ids = _enabled.Select(t => t.Id).ToHashSet();
        lock (_lastAddress)
            foreach (var stale in _lastAddress.Keys.Where(k => !ids.Contains(k)).ToList())
            {
                _lastAddress.Remove(stale);
                _window.Remove(stale);
            }
    }

    private async Task WithGate(Action action)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try { action(); }
        finally { _gate.Release(); }
    }
}
