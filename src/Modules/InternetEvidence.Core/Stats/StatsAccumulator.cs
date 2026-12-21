using InternetEvidence.Core.Models;

namespace InternetEvidence.Core.Stats;

/// <summary>Pre-aggregated statistics of one target over a time slot (see RollupRepository).</summary>
public sealed record RollupRow
{
    public long SlotTs { get; init; }
    public int Sent { get; init; }
    public int Received { get; init; }
    public double RttSum { get; init; }
    public double? RttMin { get; init; }
    public double? RttMax { get; init; }
    public double JitterSum { get; init; }
    public int JitterPairs { get; init; }
    public long? FirstOkTs { get; init; }
    public double? FirstOkRtt { get; init; }
    public long? LastOkTs { get; init; }
    public double? LastOkRtt { get; init; }
}

/// <summary>
/// Streaming statistics for one target, exactly as defined in MEASUREMENT-METHOD §6.
/// Samples (or pre-aggregated rollup rows) must be added in time order. Jitter pairs two
/// consecutive successful samples unless <paramref name="gapBetween"/> reports a monitoring gap
/// between them.
/// </summary>
public sealed class StatsAccumulator(bool keepRtts = false, Func<long, long, bool>? gapBetween = null)
{
    private readonly List<double>? _rtts = keepRtts ? [] : null;
    private readonly Func<long, long, bool> _gapBetween = gapBetween ?? ((_, _) => false);
    private double? _lastRtt;
    private long _lastTs;
    private double _jitterSum;
    private int _jitterPairs;
    private double _rttSum;
    private long? _firstOkTs;
    private double? _firstOkRtt;

    public int Sent { get; private set; }
    public int Received { get; private set; }
    public double? Min { get; private set; }
    public double? Max { get; private set; }

    public void Add(bool ok, double? rttMs, long ts = 0)
    {
        Sent++;
        if (!ok || rttMs is not { } rtt) return;

        Received++;
        _rttSum += rtt;
        Min = Min is { } mn ? Math.Min(mn, rtt) : rtt;
        Max = Max is { } mx ? Math.Max(mx, rtt) : rtt;
        _rtts?.Add(rtt);
        if (_firstOkTs is null) (_firstOkTs, _firstOkRtt) = (ts, rtt);
        Pair(rtt, ts);
        _lastRtt = rtt;
        _lastTs = ts;
    }

    /// <summary>Adds a pre-aggregated slot. The slot must come after everything added so far.</summary>
    public void Merge(RollupRow row)
    {
        if (_rtts is not null) throw new InvalidOperationException("Cannot merge rollups when keeping raw RTTs");
        Sent += row.Sent;
        Received += row.Received;
        _rttSum += row.RttSum;
        if (row.RttMin is { } rmin) Min = Min is { } mn ? Math.Min(mn, rmin) : rmin;
        if (row.RttMax is { } rmax) Max = Max is { } mx ? Math.Max(mx, rmax) : rmax;
        _jitterSum += row.JitterSum;
        _jitterPairs += row.JitterPairs;
        if (row.FirstOkRtt is { } first && row.FirstOkTs is { } firstTs)
        {
            if (_firstOkTs is null) (_firstOkTs, _firstOkRtt) = (firstTs, first);
            Pair(first, firstTs);
        }
        if (row.LastOkRtt is { } last && row.LastOkTs is { } lastTs)
        {
            _lastRtt = last;
            _lastTs = lastTs;
        }
    }

    /// <summary>Marks a monitoring gap: the next success does not pair with the previous one.</summary>
    public void Break() => _lastRtt = null;

    private void Pair(double rtt, long ts)
    {
        if (_lastRtt is { } prev && !_gapBetween(_lastTs, ts))
        {
            _jitterSum += Math.Abs(rtt - prev);
            _jitterPairs++;
        }
    }

    public double? LossPct => Sent == 0 ? null : Round2((Sent - Received) * 100.0 / Sent);
    public double? Avg => Received == 0 ? null : Round1(_rttSum / Received);
    public double? Jitter => _jitterPairs == 0 ? null : Round1(_jitterSum / _jitterPairs);

    /// <summary>95th percentile, nearest-rank method. Requires keepRtts.</summary>
    public double? P95
    {
        get
        {
            if (_rtts is null) throw new InvalidOperationException("P95 requires keepRtts: true");
            if (_rtts.Count == 0) return null;
            _rtts.Sort();
            var rank = (int)Math.Ceiling(0.95 * _rtts.Count);
            return Round1(_rtts[rank - 1]);
        }
    }

    /// <summary>Snapshot as a rollup row (unrounded sums), used to store pre-aggregated slots.</summary>
    public RollupRow ToRollup(long slotTs) => new()
    {
        SlotTs = slotTs,
        Sent = Sent,
        Received = Received,
        RttSum = _rttSum,
        RttMin = Min,
        RttMax = Max,
        JitterSum = _jitterSum,
        JitterPairs = _jitterPairs,
        FirstOkTs = _firstOkTs,
        FirstOkRtt = _firstOkRtt,
        LastOkTs = Received > 0 ? _lastTs : null,
        LastOkRtt = Received > 0 ? _lastRtt : null,
    };

    public TargetStats ToTargetStats(long targetId, double? p95 = null) => new()
    {
        TargetId = targetId,
        Sent = Sent,
        Received = Received,
        LossPct = LossPct,
        RttMinMs = Min is { } mn ? Round1(mn) : null,
        RttAvgMs = Avg,
        RttMaxMs = Max is { } mx ? Round1(mx) : null,
        RttP95Ms = _rtts is null ? p95 : P95,
        JitterMs = Jitter,
    };

    public SeriesPoint ToSeriesPoint(long t) => new()
    {
        T = t,
        Sent = Sent,
        Received = Received,
        LossPct = LossPct,
        RttAvgMs = Avg,
        RttMaxMs = Max is { } mx ? Round1(mx) : null,
        JitterMs = Jitter,
    };

    public WindowStats ToWindowStats() => new(Sent, Received, LossPct, Avg, Jitter);

    internal static double Round1(double v) => Math.Round(v, 1, MidpointRounding.AwayFromZero);
    internal static double Round2(double v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
}

/// <summary>Answers "is there a monitoring gap between two sample timestamps?" in O(log n).</summary>
public sealed class GapIndex
{
    private readonly long[] _starts;

    public GapIndex(IEnumerable<Gap> gaps) => _starts = gaps.Select(g => g.StartTs).Order().ToArray();

    public static readonly GapIndex Empty = new([]);

    /// <summary>True when a gap starts strictly between <paramref name="a"/> and <paramref name="b"/>.</summary>
    public bool Between(long a, long b)
    {
        if (_starts.Length == 0 || b <= a) return false;
        var i = Array.BinarySearch(_starts, a + 1);
        if (i < 0) i = ~i;
        return i < _starts.Length && _starts[i] < b;
    }
}
