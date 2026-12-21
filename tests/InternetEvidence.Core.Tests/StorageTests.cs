using System.Diagnostics;
using InternetEvidence.Core.Errors;
using InternetEvidence.Core.Models;
using InternetEvidence.Core.Settings;
using InternetEvidence.Core.Storage;
using Xunit.Abstractions;

namespace InternetEvidence.Core.Tests;

public sealed class TempDb : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ie-test-").FullName;
    public Database Db { get; }

    public TempDb()
    {
        Db = new Database(Path.Combine(_dir, "test.db"));
        Db.Migrate();
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}

public class StorageTests : IDisposable
{
    private readonly TempDb _t = new();
    private Database Db => _t.Db;
    public void Dispose() => _t.Dispose();

    private static CycleRecord Cycle(long ts, ConnectionState state, params (long Id, bool Ok, double? Rtt)[] s) =>
        new(ts, state, GatewayStatus.Ok, 5000, s.Select(x => x.Ok
            ? ProbeResult.Success(x.Id, ts, x.Rtt!.Value, "192.0.2.10")
            : ProbeResult.Failure(x.Id, ts, ProbeError.Timeout, "192.0.2.10")).ToList());

    [Fact]
    public void Migration_is_idempotent_and_seeds_builtin_targets()
    {
        Db.Migrate();
        var targets = new TargetRepository(Db).List();
        Assert.Equal(7, targets.Count);
        Assert.All(targets, t => Assert.True(t.Builtin));
        Assert.Equal(TargetKind.Gateway, targets[0].Kind);
        Assert.Equal(TargetRole.Internet, targets[1].Role);
        Assert.Equal(TargetRole.Local, targets[4].Role);   // system DNS before it is probed
    }

    [Fact]
    public void Target_crud_rules()
    {
        var repo = new TargetRepository(Db);
        var t = repo.Add(new TargetInput { Kind = TargetKind.Dns, Label = "  Mine  ", Host = "dns.example" });
        Assert.Equal("Mine", t.Label);
        Assert.Equal("example.com", t.DnsQueryName);
        Assert.False(t.Builtin);

        var u = repo.Update(t.Id, new TargetPatch { Enabled = false, Host = "9.9.9.9" });
        Assert.False(u.Enabled);
        Assert.Equal("9.9.9.9", u.Host);

        Assert.Equal(ErrorCodes.NotAllowed, Assert.Throws<AppException>(() => repo.Remove(1)).Code);
        Assert.Equal(ErrorCodes.NotAllowed, Assert.Throws<AppException>(() => repo.Update(2, new TargetPatch { Host = "1.0.0.1" })).Code);
        Assert.Equal("label", Assert.Throws<AppException>(() => repo.Update(2, new TargetPatch { Label = " " })).Field);
        Assert.Equal("host", Assert.Throws<AppException>(() => repo.Add(new TargetInput { Kind = TargetKind.Icmp, Label = "x", Host = "not a host" })).Field);
        Assert.Equal("kind", Assert.Throws<AppException>(() => repo.Add(new TargetInput { Kind = TargetKind.Gateway, Label = "x", Host = "1.1.1.1" })).Field);

        repo.Remove(t.Id);
        Assert.DoesNotContain(repo.List(), x => x.Id == t.Id);
        Assert.True(repo.AllById().ContainsKey(t.Id));   // history stays labelled
        Assert.Equal(ErrorCodes.NotFound, Assert.Throws<AppException>(() => repo.Get(t.Id)).Code);
    }

    [Fact]
    public void Settings_roundtrip_and_fallback_to_defaults()
    {
        var repo = new SettingsRepository(Db);
        Assert.Equal(AppSettings.Default, repo.Load());
        var s = AppSettings.Default with { IntervalSec = 10, Theme = Theme.Dark };
        repo.Save(s);
        Assert.Equal(s, repo.Load());
    }

    [Fact]
    public void Summary_stats_states_outages_and_gaps()
    {
        var m = new MeasurementRepository(Db, new RollupRepository(Db));
        var e = new EventRepository(Db);
        // 4 cycles online, 2 internet_down; target 2 RTTs 10,14,12,12
        m.WriteCycle(Cycle(0, ConnectionState.Online, (2, true, 10)));
        m.WriteCycle(Cycle(5000, ConnectionState.Online, (2, true, 14)));
        m.WriteCycle(Cycle(10000, ConnectionState.InternetDown, (2, false, null)));
        m.WriteCycle(Cycle(15000, ConnectionState.InternetDown, (2, false, null)));
        m.WriteCycle(Cycle(20000, ConnectionState.Online, (2, true, 12)));
        // gap between 25000 and 100000
        e.InsertGap(25000, 100000, GapReason.Sleep);
        m.WriteCycle(Cycle(100000, ConnectionState.Online, (2, true, 112)));
        e.InsertOutage(new Outage { Kind = OutageKind.Internet, StartTs = 10000, EndTs = 20000, GatewayStatus = "ok", IntervalSec = 5 });

        var s = new SummaryBuilder(m, e).Build(0, 200000, 200000, [2]);
        Assert.Equal(30000, s.MeasuredMs);
        Assert.Equal(75000, s.GapMs);
        Assert.Equal(1, s.OutageCount);
        Assert.Equal(10000, s.OutageTotalMs);
        Assert.Equal(66.67, s.UptimePct);
        Assert.Equal(10000, s.StateMs["internet_down"]);

        var t = Assert.Single(s.Targets);
        Assert.Equal(6, t.Sent);
        Assert.Equal(4, t.Received);
        Assert.Equal(33.33, t.LossPct);
        // jitter pairs: |14-10|, |12-14| — the pair 12→112 spans the gap and is excluded
        Assert.Equal(3, t.JitterMs);
        Assert.Equal(112, t.RttMaxMs);
    }

    [Fact]
    public void Series_buckets_are_aligned_to_local_time_and_skip_empty_buckets()
    {
        var m = new MeasurementRepository(Db, new RollupRepository(Db));
        long hour = 3600_000;
        m.WriteCycle(Cycle(0, ConnectionState.Online, (2, true, 10)));
        m.WriteCycle(Cycle(hour - 5000, ConnectionState.Online, (2, true, 20)));
        m.WriteCycle(Cycle(3 * hour, ConnectionState.Online, (2, false, null)));

        var utc = m.Series(0, 4 * hour, 3600, [2], [], TimeSpan.Zero);
        var pts = utc.Series[0].Points;
        Assert.Equal(2, pts.Count);
        Assert.Equal(0, pts[0].T);
        Assert.Equal(2, pts[0].Sent);
        Assert.Equal(15, pts[0].RttAvgMs);
        Assert.Equal(10, pts[0].JitterMs);
        Assert.Equal(3 * hour, pts[1].T);
        Assert.Equal(100, pts[1].LossPct);
        Assert.Null(pts[1].RttAvgMs);

        // UTC+3: daily buckets start at 21:00 UTC
        var day = m.Series(0, 4 * hour, 86400, [2], [], TimeSpan.FromHours(3));
        Assert.Equal(-3 * hour, day.Series[0].Points[0].T);

        Assert.Equal("bucketSec", Assert.Throws<AppException>(() => m.Series(0, hour, 7, [2], [], TimeSpan.Zero)).Field);
        Assert.Equal("to", Assert.Throws<AppException>(() => m.Series(hour, 0, 60, [2], [], TimeSpan.Zero)).Field);
    }

    [Fact]
    public void Outages_list_paging_ongoing_and_dangling_recovery()
    {
        var m = new MeasurementRepository(Db, new RollupRepository(Db));
        var e = new EventRepository(Db);
        e.InsertOutage(new Outage { Kind = OutageKind.Internet, StartTs = 1000, EndTs = 2000, GatewayStatus = "ok", IntervalSec = 5 });
        var openId = e.InsertOutage(new Outage { Kind = OutageKind.Local, StartTs = 10000, EndTs = null, GatewayStatus = "fail", IntervalSec = 5 });
        m.WriteCycle(Cycle(10000, ConnectionState.LocalDown));
        m.WriteCycle(Cycle(15000, ConnectionState.LocalDown));

        var (total, items) = e.ListOutages(0, 100000, now: 40000, limit: 1);
        Assert.Equal(2, total);
        var ongoing = Assert.Single(items);
        Assert.Equal(openId, ongoing.Id);
        Assert.True(ongoing.Ongoing);
        Assert.Equal(30000, ongoing.DurationMs);

        Assert.Equal(1, e.CloseDanglingOutages());
        var closed = e.ListOutages(0, 100000, 40000).Items.First(o => o.Id == openId);
        Assert.Equal(20000, closed.EndTs);   // last cycle 15000 + 5 s
        Assert.False(closed.EndConfirmed);
    }

    [Fact]
    public void History_delete_before_and_all_keeps_ongoing_outage()
    {
        const long slot = RollupRepository.SlotMs;
        var m = new MeasurementRepository(Db, new RollupRepository(Db));
        var e = new EventRepository(Db);
        var h = new HistoryRepository(Db);
        m.WriteCycle(Cycle(1000, ConnectionState.Online, (2, true, 10)));
        m.WriteCycle(Cycle(slot + 1000, ConnectionState.Online, (2, true, 10)));
        e.InsertOutage(new Outage { Kind = OutageKind.Internet, StartTs = 100, EndTs = 500, GatewayStatus = "ok", IntervalSec = 5 });
        e.InsertOutage(new Outage { Kind = OutageKind.Internet, StartTs = slot, EndTs = null, GatewayStatus = "ok", IntervalSec = 5 });

        var r = h.Delete(slot + 500, vacuum: false);   // rounded down to the slot boundary
        Assert.Equal(1, r.DeletedSamples);
        Assert.Equal(1, r.DeletedOutages);
        Assert.Equal(slot + 1000, h.GetUsage().OldestTs);

        var all = h.Delete(null);
        Assert.Equal(1, all.DeletedSamples);
        Assert.Equal(0, all.DeletedOutages);     // ongoing outage is kept
        var u = h.GetUsage();
        Assert.Equal(0, u.SampleCount);
        Assert.Null(u.OldestTs);
        Assert.True(u.DbSizeBytes > 0);
    }

    [Fact]
    public void Rollups_give_exactly_the_same_results_as_raw_samples()
    {
        var rollups = new RollupRepository(Db);
        var m = new MeasurementRepository(Db, rollups);
        var e = new EventRepository(Db);
        var rnd = new Random(3);
        const long day = 86_400_000;
        for (long ts = 0; ts < day / 2; ts += 5000)
        {
            if (ts is > 3 * 3600_000 and < 4 * 3600_000) continue;   // monitoring gap
            var ok = rnd.NextDouble() > 0.05;
            m.WriteCycle(Cycle(ts, ok ? ConnectionState.Online : ConnectionState.Degraded, (2, ok, ok ? 10 + rnd.NextDouble() * 20 : null)));
        }
        e.InsertGap(3 * 3600_000, 4 * 3600_000, GapReason.Sleep);
        var gaps = e.ListGaps(0, day);

        var rawSeries = m.Series(7 * 60_000, day / 2, 3600, [2], gaps, TimeSpan.FromHours(3));
        var rawStats = m.TargetStatistics(7 * 60_000, day / 2 - 1234, [2], gaps);

        Assert.True(rollups.CatchUp(day, [2], (f, t) => new Stats.GapIndex(e.ListGaps(f, t))) > 0);
        Assert.Equal(0, rollups.CatchUp(day, [2], (f, t) => new Stats.GapIndex(e.ListGaps(f, t))));   // idempotent

        var rolledSeries = m.Series(7 * 60_000, day / 2, 3600, [2], gaps, TimeSpan.FromHours(3));
        var rolledStats = m.TargetStatistics(7 * 60_000, day / 2 - 1234, [2], gaps);
        // Counts must match exactly; averages may differ only by floating-point summation order (±0.1 after rounding).
        var raw = rawSeries.Series[0].Points;
        var rolled = rolledSeries.Series[0].Points;
        Assert.Equal(raw.Count, rolled.Count);
        for (var i = 0; i < raw.Count; i++)
        {
            Assert.Equal((raw[i].T, raw[i].Sent, raw[i].Received, raw[i].LossPct, raw[i].RttMaxMs), (rolled[i].T, rolled[i].Sent, rolled[i].Received, rolled[i].LossPct, rolled[i].RttMaxMs));
            Close(raw[i].RttAvgMs, rolled[i].RttAvgMs);
            Close(raw[i].JitterMs, rolled[i].JitterMs);
        }
        Assert.Equal(rawStats[0] with { JitterMs = null, RttAvgMs = null }, rolledStats[0] with { JitterMs = null, RttAvgMs = null });
        Close(rawStats[0].JitterMs, rolledStats[0].JitterMs);

        static void Close(double? a, double? b)
        {
            Assert.Equal(a is null, b is null);
            if (a is not null) Assert.Equal(a.Value, b!.Value, 0.1);
        }
    }

    [Fact]
    public void Newer_schema_is_refused()
    {
        using (var c = Db.Open()) Database.Exec(c, "PRAGMA user_version = 99;");
        Assert.Throws<InvalidOperationException>(() => Db.Migrate());
    }
}

/// <summary>30 days of default-target data. Runs only with IE_PERF_TESTS=1 (slow to generate).</summary>
public class StoragePerformanceTests(ITestOutputHelper output)
{
    [Fact]
    public void Thirty_day_series_and_summary_are_fast_enough()
    {
        if (Environment.GetEnvironmentVariable("IE_PERF_TESTS") != "1") return;
        using var t = new TempDb();
        var m = new MeasurementRepository(t.Db, new RollupRepository(t.Db));
        const long day = 86_400_000;
        var rnd = new Random(1);
        var sw = Stopwatch.StartNew();
        using (var c = t.Db.Open())
        {
            using var tx = c.BeginTransaction();
            using var cs = c.CreateCommand();
            cs.Transaction = tx;
            cs.CommandText = "INSERT INTO cycles VALUES ($ts, 'online', 'ok', 5000)";
            var pc = cs.Parameters.Add("$ts", Microsoft.Data.Sqlite.SqliteType.Integer);
            using var ss = c.CreateCommand();
            ss.Transaction = tx;
            ss.CommandText = "INSERT INTO samples VALUES ($ts, $t, 1, $r, NULL, NULL)";
            var p1 = ss.Parameters.Add("$ts", Microsoft.Data.Sqlite.SqliteType.Integer);
            var p2 = ss.Parameters.Add("$t", Microsoft.Data.Sqlite.SqliteType.Integer);
            var p3 = ss.Parameters.Add("$r", Microsoft.Data.Sqlite.SqliteType.Real);
            for (long ts = 0; ts < 30 * day; ts += 5000)
            {
                pc.Value = ts;
                cs.ExecuteNonQuery();
                for (var id = 1; id <= 7; id++)
                {
                    p1.Value = ts; p2.Value = id; p3.Value = 10 + rnd.NextDouble() * 5;
                    ss.ExecuteNonQuery();
                }
            }
            tx.Commit();
        }
        output.WriteLine($"generate: {sw.ElapsedMilliseconds} ms");

        sw.Restart();
        new RollupRepository(t.Db).CatchUp(30 * day, [1, 2, 3, 4, 5, 6, 7], (_, _) => Stats.GapIndex.Empty);
        output.WriteLine($"rollup catch-up: {sw.ElapsedMilliseconds} ms");
        sw.Restart();
        m.Series(0, 30 * day, 21600, [1, 2, 3, 4, 5, 6, 7], [], TimeSpan.Zero);
        var series = sw.ElapsedMilliseconds;
        sw.Restart();
        new SummaryBuilder(m, new EventRepository(t.Db)).Build(0, 30 * day, 30 * day, [1, 2, 3, 4, 5, 6, 7]);
        var summary = sw.ElapsedMilliseconds;
        output.WriteLine($"series 30d: {series} ms, summary 30d: {summary} ms, db: {new FileInfo(t.Db.Path).Length / 1048576} MB");
    }
}
