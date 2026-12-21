using InternetEvidence.Core.Errors;
using InternetEvidence.Core.Models;
using InternetEvidence.Core.Stats;
using Microsoft.Data.Sqlite;

namespace InternetEvidence.Core.Storage;

public sealed record CycleRecord(long Ts, ConnectionState State, GatewayStatus GatewayStatus, int IntervalMs, IReadOnlyList<ProbeResult> Samples);

public sealed record LastCycle(long Ts, int IntervalMs);

/// <summary>Raw sample row used for CSV export.</summary>
public readonly record struct SampleRow(long Ts, long TargetId, bool Ok, double? RttMs, string? Error, string? Address);

public sealed class MeasurementRepository(Database db, RollupRepository rollups)
{
    public static readonly int[] AllowedBuckets = [60, 300, 900, 3600, 21600, 86400];
    public const long MaxRangeMs = 400L * 86_400_000;

    public void WriteCycle(CycleRecord cycle)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT OR REPLACE INTO cycles (ts, state, gateway_status, interval_ms) VALUES ($ts, $s, $g, $i)";
            cmd.Parameters.AddWithValue("$ts", cycle.Ts);
            cmd.Parameters.AddWithValue("$s", Codes.ToCode(cycle.State));
            cmd.Parameters.AddWithValue("$g", Codes.ToCode(cycle.GatewayStatus));
            cmd.Parameters.AddWithValue("$i", cycle.IntervalMs);
            cmd.ExecuteNonQuery();
        }
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT OR REPLACE INTO samples (ts, target_id, ok, rtt_ms, error, address) VALUES ($ts, $t, $ok, $rtt, $err, $addr)";
            var pTs = cmd.Parameters.Add("$ts", SqliteType.Integer);
            var pT = cmd.Parameters.Add("$t", SqliteType.Integer);
            var pOk = cmd.Parameters.Add("$ok", SqliteType.Integer);
            var pRtt = cmd.Parameters.Add("$rtt", SqliteType.Real);
            var pErr = cmd.Parameters.Add("$err", SqliteType.Text);
            var pAddr = cmd.Parameters.Add("$addr", SqliteType.Text);
            foreach (var s in cycle.Samples)
            {
                pTs.Value = s.Ts;
                pT.Value = s.TargetId;
                pOk.Value = s.Ok ? 1 : 0;
                pRtt.Value = (object?)s.RttMs ?? DBNull.Value;
                pErr.Value = s.Error is { } e ? Codes.ToCode(e) : DBNull.Value;
                pAddr.Value = (object?)s.Address ?? DBNull.Value;
                cmd.ExecuteNonQuery();
            }
        }
        tx.Commit();
    }

    public LastCycle? GetLastCycle()
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT ts, interval_ms FROM cycles ORDER BY ts DESC LIMIT 1";
        using var r = cmd.ExecuteReader();
        return r.Read() ? new LastCycle(r.GetInt64(0), r.GetInt32(1)) : null;
    }

    public static void ValidateRange(long from, long to)
    {
        if (to <= from) throw AppException.Invalid("to", "to must be greater than from");
        if (to - from > MaxRangeMs) throw AppException.Invalid("to", "Range is too long (max 400 days)");
    }

    /// <summary>Time spent in each state, from cycle rows (each cycle covers its interval).</summary>
    public Dictionary<ConnectionState, long> StateDurations(long from, long to)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT state, SUM(interval_ms) FROM cycles WHERE ts >= $f AND ts < $t GROUP BY state";
        cmd.Parameters.AddWithValue("$f", from);
        cmd.Parameters.AddWithValue("$t", to);
        using var r = cmd.ExecuteReader();
        var d = Enum.GetValues<ConnectionState>().ToDictionary(s => s, _ => 0L);
        while (r.Read()) d[Codes.Parse<ConnectionState>(r.GetString(0))] = r.GetInt64(1);
        return d;
    }

    /// <summary>
    /// Per-target statistics over [from, to). Long ranges use 15-minute rollups for complete slots
    /// and raw samples for the rest; p95 is always computed exactly from raw samples.
    /// </summary>
    public IReadOnlyList<TargetStats> TargetStatistics(long from, long to, IEnumerable<long> targetIds, IReadOnlyList<Gap> gaps)
    {
        var gapIndex = new GapIndex(gaps);
        var watermark = rollups.GetWatermark();
        using var c = db.Open();
        var result = new List<TargetStats>();
        foreach (var id in targetIds)
        {
            var acc = new StatsAccumulator(gapBetween: gapIndex.Between);
            ForEachSegment(c, id, from, to, watermark,
                (ts, ok, rtt) => acc.Add(ok, rtt, ts),
                row => acc.Merge(row));
            result.Add(acc.ToTargetStats(id, P95(c, id, from, to, acc.Received)));
        }
        return result;
    }

    /// <summary>
    /// Bucketed series. Buckets are aligned to local time using the UTC offset at <paramref name="from"/>
    /// so that daily buckets start at local midnight. Empty buckets are omitted.
    /// </summary>
    public SeriesResult Series(long from, long to, int bucketSec, IEnumerable<long> targetIds, IReadOnlyList<Gap> gaps, TimeSpan utcOffset)
    {
        ValidateRange(from, to);
        if (!AllowedBuckets.Contains(bucketSec)) throw AppException.Invalid("bucketSec", "Unsupported bucketSec");

        long bucketMs = bucketSec * 1000L;
        long offsetMs = (long)utcOffset.TotalMilliseconds;
        long BucketOf(long ts) => (long)Math.Floor((ts + offsetMs) / (double)bucketMs) * bucketMs - offsetMs;

        var gapIndex = new GapIndex(gaps);
        // Rollups can only feed buckets that are whole multiples of a slot.
        var watermark = bucketMs >= RollupRepository.SlotMs ? rollups.GetWatermark() : null;
        using var c = db.Open();
        var series = new List<TargetSeries>();
        foreach (var id in targetIds)
        {
            var points = new List<SeriesPoint>();
            StatsAccumulator? acc = null;
            long current = long.MinValue;
            StatsAccumulator Bucket(long ts)
            {
                var b = BucketOf(ts);
                if (b != current || acc is null)
                {
                    if (acc is not null) points.Add(acc.ToSeriesPoint(current));
                    acc = new StatsAccumulator(gapBetween: gapIndex.Between);
                    current = b;
                }
                return acc;
            }
            ForEachSegment(c, id, from, to, watermark,
                (ts, ok, rtt) => Bucket(ts).Add(ok, rtt, ts),
                row => Bucket(row.SlotTs).Merge(row));
            if (acc is not null) points.Add(acc.ToSeriesPoint(current));
            series.Add(new TargetSeries(id, points));
        }
        return new SeriesResult(bucketSec, series);
    }

    /// <summary>
    /// Feeds [from, to) in time order: raw samples before the first whole slot, rollup rows for whole
    /// slots below the watermark, raw samples after that.
    /// </summary>
    private void ForEachSegment(SqliteConnection c, long targetId, long from, long to, long? watermark,
        Action<long, bool, double?> onSample, Action<RollupRow> onRollup)
    {
        var a = RollupRepository.CeilSlot(from);
        var b = watermark is { } w ? Math.Min(w, RollupRepository.FloorSlot(to)) : long.MinValue;
        if (watermark is null || a >= b)
        {
            ForEachSample(c, targetId, from, to, onSample);
            return;
        }
        ForEachSample(c, targetId, from, a, onSample);
        foreach (var row in rollups.Read(c, targetId, a, b)) onRollup(row);
        ForEachSample(c, targetId, b, to, onSample);
    }

    /// <summary>Exact 95th percentile (nearest rank) from raw RTTs of successful samples.</summary>
    private static double? P95(SqliteConnection c, long targetId, long from, long to, int received)
    {
        if (received == 0) return null;
        var values = new List<double>(received);
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT rtt_ms FROM samples WHERE target_id = $id AND ts >= $f AND ts < $t AND ok = 1 AND rtt_ms IS NOT NULL";
        cmd.Parameters.AddWithValue("$id", targetId);
        cmd.Parameters.AddWithValue("$f", from);
        cmd.Parameters.AddWithValue("$t", to);
        using (var r = cmd.ExecuteReader())
            while (r.Read()) values.Add(r.GetDouble(0));
        if (values.Count == 0) return null;
        values.Sort();
        return StatsAccumulator.Round1(values[(int)Math.Ceiling(0.95 * values.Count) - 1]);
    }

    /// <summary>Streams raw samples ordered by time (then target) for export.</summary>
    public void ExportSamples(long from, long to, Action<SampleRow> onRow)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT ts, target_id, ok, rtt_ms, error, address FROM samples WHERE ts >= $f AND ts < $t ORDER BY ts, target_id";
        cmd.Parameters.AddWithValue("$f", from);
        cmd.Parameters.AddWithValue("$t", to);
        using var r = cmd.ExecuteReader();
        while (r.Read())
            onRow(new SampleRow(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2) != 0,
                r.IsDBNull(3) ? null : r.GetDouble(3), r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5)));
    }

    private static void ForEachSample(SqliteConnection c, long targetId, long from, long to, Action<long, bool, double?> onSample)
    {
        if (to <= from) return;
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT ts, ok, rtt_ms FROM samples WHERE target_id = $id AND ts >= $f AND ts < $t ORDER BY ts";
        cmd.Parameters.AddWithValue("$id", targetId);
        cmd.Parameters.AddWithValue("$f", from);
        cmd.Parameters.AddWithValue("$t", to);
        using var r = cmd.ExecuteReader();
        while (r.Read()) onSample(r.GetInt64(0), r.GetInt64(1) != 0, r.IsDBNull(2) ? null : r.GetDouble(2));
    }
}
