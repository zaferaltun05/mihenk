using InternetEvidence.Core.Stats;
using Microsoft.Data.Sqlite;

namespace InternetEvidence.Core.Storage;

/// <summary>
/// 15-minute pre-aggregates per target, used for long ranges (charts ≥ 15 min buckets, summaries).
/// Slots are aligned to UTC multiples of 15 minutes, which also aligns them with every real
/// time zone offset. The watermark is the end of the last fully aggregated slot; data at or after
/// it is always read from raw samples. Jitter stays exact: each row keeps its first and last
/// successful RTT so pairs across slot boundaries are counted when merging.
/// </summary>
public sealed class RollupRepository(Database db)
{
    public const long SlotMs = 15 * 60_000;
    private const string WatermarkKey = "rollup_watermark";

    public static long FloorSlot(long ts) => Math.DivRem(ts, SlotMs, out var r) * SlotMs - (r < 0 ? SlotMs : 0);
    public static long CeilSlot(long ts) => FloorSlot(ts) == ts ? ts : FloorSlot(ts) + SlotMs;

    public long? GetWatermark()
    {
        using var c = db.Open();
        return GetWatermark(c);
    }

    private static long? GetWatermark(SqliteConnection c, SqliteTransaction? tx = null)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT value FROM meta WHERE key = $k";
        cmd.Parameters.AddWithValue("$k", WatermarkKey);
        return cmd.ExecuteScalar() is long v ? v : null;
    }

    /// <summary>Aggregates every complete slot between the watermark and <paramref name="now"/>. Cheap when up to date.</summary>
    public int CatchUp(long now, IEnumerable<long> targetIds, Func<long, long, GapIndex> gapsFor)
    {
        var end = FloorSlot(now);
        using var c = db.Open();
        var start = GetWatermark(c);
        if (start is null)
        {
            if (Database.Scalar(c, "SELECT MIN(ts) FROM samples") is not long min) return 0;
            start = FloorSlot(min);
        }
        if (start >= end) return 0;

        var gaps = gapsFor(start.Value, end);
        var written = 0;
        using var tx = c.BeginTransaction();
        using var read = c.CreateCommand();
        read.Transaction = tx;
        read.CommandText = "SELECT ts, ok, rtt_ms FROM samples WHERE target_id = $id AND ts >= $f AND ts < $t ORDER BY ts";
        var pId = read.Parameters.Add("$id", SqliteType.Integer);
        read.Parameters.AddWithValue("$f", start.Value);
        read.Parameters.AddWithValue("$t", end);

        using var write = c.CreateCommand();
        write.Transaction = tx;
        write.CommandText = """
            INSERT OR REPLACE INTO rollups (target_id, slot_ts, sent, received, rtt_sum, rtt_min, rtt_max, jitter_sum, jitter_pairs,
              first_ok_ts, first_ok_rtt, last_ok_ts, last_ok_rtt)
            VALUES ($id, $slot, $sent, $recv, $sum, $min, $max, $jsum, $jpairs, $fts, $frtt, $lts, $lrtt)
            """;

        foreach (var id in targetIds)
        {
            pId.Value = id;
            var rows = new List<RollupRow>();
            using (var r = read.ExecuteReader())
            {
                StatsAccumulator? acc = null;
                long slot = long.MinValue;
                while (r.Read())
                {
                    var ts = r.GetInt64(0);
                    var s = FloorSlot(ts);
                    if (s != slot)
                    {
                        if (acc is not null) rows.Add(acc.ToRollup(slot));
                        acc = new StatsAccumulator(gapBetween: gaps.Between);
                        slot = s;
                    }
                    acc!.Add(r.GetInt64(1) != 0, r.IsDBNull(2) ? null : r.GetDouble(2), ts);
                }
                if (acc is not null) rows.Add(acc.ToRollup(slot));
            }
            foreach (var row in rows)
            {
                Bind(write, id, row);
                write.ExecuteNonQuery();
                written++;
            }
        }

        using (var meta = c.CreateCommand())
        {
            meta.Transaction = tx;
            meta.CommandText = "INSERT INTO meta (key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value";
            meta.Parameters.AddWithValue("$k", WatermarkKey);
            meta.Parameters.AddWithValue("$v", end);
            meta.ExecuteNonQuery();
        }
        tx.Commit();
        return written;
    }

    /// <summary>Rollup rows of one target with slot in [from, to), in time order.</summary>
    public IReadOnlyList<RollupRow> Read(SqliteConnection c, long targetId, long from, long to)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT slot_ts, sent, received, rtt_sum, rtt_min, rtt_max, jitter_sum, jitter_pairs, first_ok_ts, first_ok_rtt, last_ok_ts, last_ok_rtt
            FROM rollups WHERE target_id = $id AND slot_ts >= $f AND slot_ts < $t ORDER BY slot_ts
            """;
        cmd.Parameters.AddWithValue("$id", targetId);
        cmd.Parameters.AddWithValue("$f", from);
        cmd.Parameters.AddWithValue("$t", to);
        using var r = cmd.ExecuteReader();
        var list = new List<RollupRow>();
        while (r.Read())
        {
            list.Add(new RollupRow
            {
                SlotTs = r.GetInt64(0),
                Sent = r.GetInt32(1),
                Received = r.GetInt32(2),
                RttSum = r.GetDouble(3),
                RttMin = r.IsDBNull(4) ? null : r.GetDouble(4),
                RttMax = r.IsDBNull(5) ? null : r.GetDouble(5),
                JitterSum = r.GetDouble(6),
                JitterPairs = r.GetInt32(7),
                FirstOkTs = r.IsDBNull(8) ? null : r.GetInt64(8),
                FirstOkRtt = r.IsDBNull(9) ? null : r.GetDouble(9),
                LastOkTs = r.IsDBNull(10) ? null : r.GetInt64(10),
                LastOkRtt = r.IsDBNull(11) ? null : r.GetDouble(11),
            });
        }
        return list;
    }

    /// <summary>Called inside a history deletion. <paramref name="before"/> must be slot aligned; null = everything.</summary>
    internal static void Delete(SqliteConnection c, SqliteTransaction tx, long? before)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        if (before is null)
        {
            cmd.CommandText = "DELETE FROM rollups; DELETE FROM meta WHERE key = $k;";
            cmd.Parameters.AddWithValue("$k", WatermarkKey);
        }
        else
        {
            cmd.CommandText = "DELETE FROM rollups WHERE slot_ts < $b";
            cmd.Parameters.AddWithValue("$b", before.Value);
        }
        cmd.ExecuteNonQuery();
    }

    private static void Bind(SqliteCommand cmd, long id, RollupRow row)
    {
        cmd.Parameters.Clear();
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$slot", row.SlotTs);
        cmd.Parameters.AddWithValue("$sent", row.Sent);
        cmd.Parameters.AddWithValue("$recv", row.Received);
        cmd.Parameters.AddWithValue("$sum", row.RttSum);
        cmd.Parameters.AddWithValue("$min", (object?)row.RttMin ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$max", (object?)row.RttMax ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$jsum", row.JitterSum);
        cmd.Parameters.AddWithValue("$jpairs", row.JitterPairs);
        cmd.Parameters.AddWithValue("$fts", (object?)row.FirstOkTs ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$frtt", (object?)row.FirstOkRtt ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$lts", (object?)row.LastOkTs ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$lrtt", (object?)row.LastOkRtt ?? DBNull.Value);
    }
}
