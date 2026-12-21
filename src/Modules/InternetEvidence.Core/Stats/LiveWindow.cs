using InternetEvidence.Core.Models;

namespace InternetEvidence.Core.Stats;

/// <summary>Rolling window (default 60 s) of recent samples per target for the live view.</summary>
public sealed class LiveWindow(long windowMs = 60_000)
{
    private readonly Dictionary<long, Queue<ProbeResult>> _byTarget = [];
    private readonly Lock _lock = new();

    public void Add(ProbeResult sample)
    {
        lock (_lock)
        {
            if (!_byTarget.TryGetValue(sample.TargetId, out var q))
                _byTarget[sample.TargetId] = q = new Queue<ProbeResult>();
            q.Enqueue(sample);
            while (q.Count > 0 && q.Peek().Ts <= sample.Ts - windowMs) q.Dequeue();
        }
    }

    /// <summary>Clears jitter continuity after a gap by dropping older samples.</summary>
    public void Clear()
    {
        lock (_lock) _byTarget.Clear();
    }

    public void Remove(long targetId)
    {
        lock (_lock) _byTarget.Remove(targetId);
    }

    public WindowStats Get(long targetId)
    {
        lock (_lock)
        {
            if (!_byTarget.TryGetValue(targetId, out var q) || q.Count == 0) return WindowStats.Empty;
            var acc = new StatsAccumulator();
            foreach (var s in q) acc.Add(s.Ok, s.RttMs);
            return acc.ToWindowStats();
        }
    }
}
