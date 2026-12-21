using System.Text;
using InternetEvidence.Core.Models;
using InternetEvidence.Core.Reports;
using InternetEvidence.Core.Storage;

namespace InternetEvidence.Core.Tests;

public class CsvExporterTests : IDisposable
{
    private readonly TempDb _t = new();
    private readonly CsvExporter _csv;
    private readonly MeasurementRepository _m;
    private readonly EventRepository _e;
    private readonly TargetRepository _targets;

    public CsvExporterTests()
    {
        _m = new MeasurementRepository(_t.Db, new RollupRepository(_t.Db));
        _e = new EventRepository(_t.Db);
        _targets = new TargetRepository(_t.Db);
        _csv = new CsvExporter(_m, _e, new SummaryBuilder(_m, _e), _targets.AllById, TimeZoneInfo.CreateCustomTimeZone("T3", TimeSpan.FromHours(3), "T3", "T3"));
    }

    public void Dispose() => _t.Dispose();

    private string Export(CsvDataset d)
    {
        using var ms = new MemoryStream();
        _csv.Write(ms, d, 0, 1_000_000, 1_000_000);
        var bytes = ms.ToArray();
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);   // UTF-8 BOM
        return Encoding.UTF8.GetString(bytes[3..]);
    }

    [Fact]
    public void Samples_have_header_utc_and_local_time_and_crlf()
    {
        var t = _targets.Add(new TargetInput { Kind = TargetKind.Icmp, Label = "=HYPERLINK(\"x\"), şube", Host = "203.0.113.9" });
        _m.WriteCycle(new CycleRecord(1500, ConnectionState.Online, GatewayStatus.Ok, 5000,
            [ProbeResult.Success(t.Id, 1500, 12.25, "203.0.113.9"), ProbeResult.Failure(2, 1500, ProbeError.Timeout, "1.1.1.1")]));

        var lines = Export(CsvDataset.Samples).Split("\r\n");
        Assert.Equal("timestamp_utc,timestamp_local,target_id,target_label,target_kind,address,ok,rtt_ms,error", lines[0]);
        Assert.Equal("1970-01-01T00:00:01.500Z,1970-01-01 03:00:01,2,Cloudflare,icmp,1.1.1.1,0,,timeout", lines[1]);
        // formula neutralised, quotes doubled, Turkish characters preserved
        Assert.Equal($"1970-01-01T00:00:01.500Z,1970-01-01 03:00:01,{t.Id},\"'=HYPERLINK(\"\"x\"\"), şube\",icmp,203.0.113.9,1,12.3,", lines[2]);
    }

    [Fact]
    public void Outages_and_summary()
    {
        _e.InsertOutage(new Outage { Kind = OutageKind.Internet, StartTs = 10_000, EndTs = 40_000, GatewayStatus = "ok", IntervalSec = 5, Cycles = new OutageCycles { InternetDown = 6 } });
        _m.WriteCycle(new CycleRecord(0, ConnectionState.Online, GatewayStatus.Ok, 5000, [ProbeResult.Success(2, 0, 10)]));

        var outages = Export(CsvDataset.Outages).Split("\r\n");
        Assert.Equal("1,internet,1970-01-01T00:00:10.000Z,1970-01-01T00:00:40.000Z,1970-01-01 03:00:10,1970-01-01 03:00:40,30,0,1,ok,6,0,0,5", outages[1]);

        var summary = Export(CsvDataset.Summary).Split("\r\n");
        Assert.StartsWith("range_start_utc,", summary[0]);
        Assert.Contains(",2,Cloudflare,icmp,1,1,0,10,10,10,10,", summary[1] + ",");
        Assert.Equal(3, summary.Length);   // header + one target + trailing empty
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("-5", "-5")]
    [InlineData("-cmd", "'-cmd")]
    [InlineData("a\"b", "\"a\"\"b\"")]
    [InlineData("a\nb", "\"a\nb\"")]
    public void Escaping(string input, string expected) => Assert.Equal(expected, CsvExporter.Escape(input));
}
