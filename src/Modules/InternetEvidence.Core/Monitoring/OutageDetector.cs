using InternetEvidence.Core.Models;

namespace InternetEvidence.Core.Monitoring;

public enum OutageTransitionKind { None, Started, Updated, Ended }

public readonly record struct OutageTransition(OutageTransitionKind Kind, Outage? Outage)
{
    public static readonly OutageTransition None = new(OutageTransitionKind.None, null);
}

/// <summary>
/// Implements MEASUREMENT-METHOD §4. Feed it one cycle at a time in time order.
/// Outage ids are assigned by storage; the detector keeps the id it is given via <see cref="AssignId"/>.
/// </summary>
public sealed class OutageDetector
{
    private Run? _run;          // current down run (pending or confirmed)
    private long _lastDownTs;

    public OutageDetector(int confirmCycles) => ConfirmCycles = confirmCycles;

    public int ConfirmCycles { get; set; }
    public bool HasOngoing => _run is { Confirmed: true };

    public OutageTransition Process(long ts, ConnectionState state, GatewayStatus gateway, int intervalSec)
    {
        if (!state.IsDown())
        {
            if (_run is null) return OutageTransition.None;
            var run = _run;
            _run = null;
            if (!run.Confirmed) return OutageTransition.None;
            return new(OutageTransitionKind.Ended, run.ToOutage(endTs: ts, endConfirmed: true, now: ts));
        }

        _run ??= new Run(ts, intervalSec);
        _run.Count(state, gateway);
        _lastDownTs = ts;

        if (!_run.Confirmed && _run.Total >= ConfirmCycles)
        {
            _run.Confirmed = true;
            return new(OutageTransitionKind.Started, _run.ToOutage(null, true, ts));
        }
        return _run.Confirmed
            ? new(OutageTransitionKind.Updated, _run.ToOutage(null, true, ts))
            : OutageTransition.None;
    }

    /// <summary>
    /// Monitoring stopped (sleep, pause, exit, stall). Closes an ongoing outage at the last down cycle
    /// plus one interval with endConfirmed = false, and discards an unconfirmed run.
    /// </summary>
    public Outage? CloseForGap()
    {
        var run = _run;
        _run = null;
        if (run is not { Confirmed: true }) return null;
        var end = _lastDownTs + run.IntervalSec * 1000L;
        return run.ToOutage(end, endConfirmed: false, now: end);
    }

    public void AssignId(long id)
    {
        if (_run is { Confirmed: true }) _run.Id = id;
    }

    /// <summary>The ongoing outage with duration up to <paramref name="now"/>, or null.</summary>
    public Outage? Current(long now) => _run is { Confirmed: true } r ? r.ToOutage(null, true, now) : null;

    private sealed class Run(long startTs, int intervalSec)
    {
        private readonly HashSet<GatewayStatus> _gateway = [];
        public long Id;
        public bool Confirmed;
        public int IntervalSec { get; } = intervalSec;
        public int Internet, Local, NoNetwork;
        public int Total => Internet + Local + NoNetwork;

        public void Count(ConnectionState s, GatewayStatus g)
        {
            switch (s)
            {
                case ConnectionState.InternetDown: Internet++; break;
                case ConnectionState.LocalDown: Local++; break;
                case ConnectionState.NoNetwork: NoNetwork++; break;
            }
            _gateway.Add(g);
        }

        public Outage ToOutage(long? endTs, bool endConfirmed, long now) => new()
        {
            Id = Id,
            Kind = NoNetwork * 2 > Total ? OutageKind.NoNetwork
                 : Local * 2 > Total ? OutageKind.Local
                 : OutageKind.Internet,
            StartTs = startTs,
            EndTs = endTs,
            DurationMs = Math.Max(0, (endTs ?? now) - startTs),
            Ongoing = endTs is null,
            EndConfirmed = endConfirmed,
            GatewayStatus = _gateway.Count == 1 ? _gateway.First().ToString().ToLowerInvariant() : "mixed",
            Cycles = new OutageCycles { InternetDown = Internet, LocalDown = Local, NoNetwork = NoNetwork },
            IntervalSec = IntervalSec,
        };
    }
}
