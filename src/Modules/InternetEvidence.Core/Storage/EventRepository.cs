using InternetEvidence.Core.Models;
using Microsoft.Data.Sqlite;

namespace InternetEvidence.Core.Storage;

/// <summary>Outages and monitoring gaps.</summary>
public sealed class EventRepository(Database db)
{
    public long InsertOutage(Outage o)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO outages (kind, start_ts, end_ts, end_confirmed, gateway_status, cycles_internet, cycles_local, cycles_no_network, interval_sec)
            VALUES ($kind, $start, $end, $confirmed, $gw, $ci, $cl, $cn, $interval) RETURNING id
            """;
        Bind(cmd, o);
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    public void UpdateOutage(Outage o)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            UPDATE outages SET kind = $kind, start_ts = $start, end_ts = $end, end_confirmed = $confirmed, gateway_status = $gw,
              cycles_internet = $ci, cycles_local = $cl, cycles_no_network = $cn, interval_sec = $interval
            WHERE id = $id
            """;
        Bind(cmd, o);
        cmd.Parameters.AddWithValue("$id", o.Id);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Closes outages left open by a crash or forced exit: end = last cycle at or after the start + interval,
    /// unconfirmed. Returns how many were closed.
    /// </summary>
    public int CloseDanglingOutages()
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            UPDATE outages SET end_confirmed = 0,
              end_ts = COALESCE((SELECT MAX(ts) FROM cycles WHERE ts >= outages.start_ts), outages.start_ts) + interval_sec * 1000
            WHERE end_ts IS NULL
            """;
        return cmd.ExecuteNonQuery();
    }

    /// <summary>Outages overlapping [from, to), newest first. Ongoing outages get their duration up to <paramref name="now"/>.</summary>
    public (int Total, IReadOnlyList<Outage> Items) ListOutages(long from, long to, long now, int limit = int.MaxValue, int offset = 0)
    {
        using var c = db.Open();
        int total;
        using (var count = c.CreateCommand())
        {
            count.CommandText = "SELECT COUNT(*) FROM outages WHERE start_ts < $t AND COALESCE(end_ts, $now) > $f";
            AddRange(count, from, to, now);
            total = Convert.ToInt32(count.ExecuteScalar());
        }

        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT id, kind, start_ts, end_ts, end_confirmed, gateway_status, cycles_internet, cycles_local, cycles_no_network, interval_sec
            FROM outages WHERE start_ts < $t AND COALESCE(end_ts, $now) > $f
            ORDER BY start_ts DESC LIMIT $limit OFFSET $offset
            """;
        AddRange(cmd, from, to, now);
        cmd.Parameters.AddWithValue("$limit", limit);
        cmd.Parameters.AddWithValue("$offset", offset);
        using var r = cmd.ExecuteReader();
        var items = new List<Outage>();
        while (r.Read())
        {
            long? end = r.IsDBNull(3) ? null : r.GetInt64(3);
            var start = r.GetInt64(2);
            items.Add(new Outage
            {
                Id = r.GetInt64(0),
                Kind = Codes.Parse<OutageKind>(r.GetString(1)),
                StartTs = start,
                EndTs = end,
                DurationMs = Math.Max(0, (end ?? now) - start),
                Ongoing = end is null,
                EndConfirmed = r.GetInt64(4) != 0,
                GatewayStatus = r.GetString(5),
                Cycles = new OutageCycles { InternetDown = r.GetInt32(6), LocalDown = r.GetInt32(7), NoNetwork = r.GetInt32(8) },
                IntervalSec = r.GetInt32(9),
            });
        }
        return (total, items);
    }

    public long InsertGap(long start, long end, GapReason reason)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO gaps (start_ts, end_ts, reason) VALUES ($s, $e, $r) RETURNING id";
        cmd.Parameters.AddWithValue("$s", start);
        cmd.Parameters.AddWithValue("$e", end);
        cmd.Parameters.AddWithValue("$r", Codes.ToCode(reason));
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    /// <summary>Gaps overlapping [from, to), oldest first.</summary>
    public IReadOnlyList<Gap> ListGaps(long from, long to)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, start_ts, end_ts, reason FROM gaps WHERE start_ts < $t AND end_ts > $f ORDER BY start_ts";
        cmd.Parameters.AddWithValue("$f", from);
        cmd.Parameters.AddWithValue("$t", to);
        using var r = cmd.ExecuteReader();
        var list = new List<Gap>();
        while (r.Read()) list.Add(new Gap(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), Codes.Parse<GapReason>(r.GetString(3))));
        return list;
    }

    private static void Bind(SqliteCommand cmd, Outage o)
    {
        cmd.Parameters.AddWithValue("$kind", Codes.ToCode(o.Kind));
        cmd.Parameters.AddWithValue("$start", o.StartTs);
        cmd.Parameters.AddWithValue("$end", (object?)o.EndTs ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$confirmed", o.EndConfirmed ? 1 : 0);
        cmd.Parameters.AddWithValue("$gw", o.GatewayStatus);
        cmd.Parameters.AddWithValue("$ci", o.Cycles.InternetDown);
        cmd.Parameters.AddWithValue("$cl", o.Cycles.LocalDown);
        cmd.Parameters.AddWithValue("$cn", o.Cycles.NoNetwork);
        cmd.Parameters.AddWithValue("$interval", o.IntervalSec);
    }

    private static void AddRange(SqliteCommand cmd, long from, long to, long now)
    {
        cmd.Parameters.AddWithValue("$f", from);
        cmd.Parameters.AddWithValue("$t", to);
        cmd.Parameters.AddWithValue("$now", now);
    }
}
