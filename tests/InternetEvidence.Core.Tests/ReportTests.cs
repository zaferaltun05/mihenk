using InternetEvidence.Core.Localization;
using InternetEvidence.Core.Models;
using InternetEvidence.Core.Reports;
using InternetEvidence.Core.Settings;
using InternetEvidence.Core.Storage;

namespace InternetEvidence.Core.Tests;

public class ReportTests : IDisposable
{
    private readonly TempDb _t = new();
    private readonly ReportModelBuilder _builder;
    private readonly TargetRepository _targets;
    private static readonly TimeZoneInfo Tz = TimeZoneInfo.CreateCustomTimeZone("T3", TimeSpan.FromHours(3), "T3", "T3");

    public ReportTests()
    {
        var m = new MeasurementRepository(_t.Db, new RollupRepository(_t.Db));
        var e = new EventRepository(_t.Db);
        _targets = new TargetRepository(_t.Db);
        _builder = new ReportModelBuilder(new SummaryBuilder(m, e), m, e, () => _targets.List());

        for (long ts = 0; ts < 3600_000; ts += 5000)
        {
            var down = ts is >= 600_000 and < 660_000;
            m.WriteCycle(new CycleRecord(ts, down ? ConnectionState.InternetDown : ConnectionState.Online, GatewayStatus.Ok, 5000,
                [down ? ProbeResult.Failure(2, ts, ProbeError.Timeout) : ProbeResult.Success(2, ts, 12 + ts % 7),
                 ProbeResult.Success(1, ts, 1)]));
        }
        e.InsertOutage(new Outage { Kind = OutageKind.Internet, StartTs = 600_000, EndTs = 660_000, GatewayStatus = "ok", IntervalSec = 5, Cycles = new OutageCycles { InternetDown = 12 } });
        e.InsertGap(3_000_000, 3_100_000, GapReason.Sleep);
        _targets.Update(2, new TargetPatch { Label = "<script>alert(1)</script>" });
    }

    public void Dispose() => _t.Dispose();

    [Fact]
    public void Strings_have_identical_keys_in_both_languages()
    {
        Assert.Equal(Strings.En.Keys.Order(), Strings.Tr.Keys.Order());
        Assert.All(Strings.Tr.Keys, k => Assert.False(string.IsNullOrWhiteSpace(Strings.Tr[k])));
    }

    [Theory]
    [InlineData("en", "Internet Connection Report", "Availability")]
    [InlineData("tr", "İnternet Bağlantı Raporu", "Erişilebilirlik")]
    public void Renders_complete_report(string lang, string title, string uptime)
    {
        var model = _builder.Build(0, 3600_000, 3600_000, AppSettings.Default, "1.0.0", Tz);
        var html = new ReportHtmlRenderer(Strings.For(lang), Tz).Render(model);

        Assert.StartsWith("<!DOCTYPE html>", html);
        Assert.Contains(title, html);
        Assert.Contains(uptime, html);
        Assert.Contains("<svg", html);
        Assert.Contains("class=\"outage\"", html);           // outage band on chart
        Assert.Contains("class=\"gap\"", html);              // gap band on chart
        Assert.Contains(lang == "tr" ? "Bilgisayar uykudaydı" : "Computer asleep", html);
        Assert.Contains(Strings.For(lang)["report.disclaimer"], html);
        Assert.DoesNotContain("<script>", html);             // labels are encoded
        Assert.Contains("&lt;script&gt;", html);
    }

    [Fact]
    public void Report_never_blames_a_provider()
    {
        foreach (var s in new[] { Strings.En, Strings.Tr })
        foreach (var key in s.Keys)
        {
            var text = s[key].ToLowerInvariant();
            Assert.DoesNotContain("isp", text.Split(' ', '(', ')', ',', '.'));
            Assert.DoesNotContain("provider", text);
            Assert.DoesNotContain("sağlayıcı", text);
        }
    }

    [Fact]
    public void Chart_paths_start_with_a_move_command()
    {
        // Regression: the first point used to be emitted as "L" (overflow in p.T - long.MinValue),
        // which makes the whole SVG path invalid and the chart silently empty.
        var model = _builder.Build(0, 3600_000, 3600_000, AppSettings.Default, "1.0.0", Tz);
        var html = new ReportHtmlRenderer(Strings.En, Tz).Render(model);
        var paths = System.Text.RegularExpressions.Regex.Matches(html, "<path d=\"([^\"]*)\"");
        Assert.NotEmpty(paths);
        Assert.All(paths, p => Assert.StartsWith("M", p.Groups[1].Value));
    }

    [Theory]
    [InlineData("en", "100.00%")]
    [InlineData("tr", "%100,00")]
    public void Percent_follows_language_convention(string lang, string expected)
    {
        var model = _builder.Build(3_200_000, 3_500_000, 3_500_000, AppSettings.Default, "1.0.0", Tz);
        var html = new ReportHtmlRenderer(Strings.For(lang), Tz).Render(model);
        Assert.Contains(expected, html);
    }

    [Fact]
    public void Empty_period_renders_without_charts_data()
    {
        var model = _builder.Build(10 * 86_400_000L, 11 * 86_400_000L, 11 * 86_400_000L, AppSettings.Default, "1.0.0", Tz);
        var html = new ReportHtmlRenderer(Strings.En, Tz).Render(model);
        Assert.Contains("No measurements in this period.", html);
        Assert.Contains("No outages were detected", html);
    }

    [Theory]
    [InlineData(0.3, 0.32)]
    [InlineData(1, 1)]
    [InlineData(7, 8)]
    [InlineData(12, 12)]
    [InlineData(23, 24)]
    [InlineData(47, 60)]
    [InlineData(100, 100)]
    public void Nice_axis_maximum(double v, double expected) => Assert.Equal(expected, ReportHtmlRenderer.NiceCeiling(v), 6);

    [Theory]
    [InlineData(3600_000L, 60)]
    [InlineData(86_400_000L, 300)]
    [InlineData(7 * 86_400_000L, 3600)]
    [InlineData(30 * 86_400_000L, 21600)]
    [InlineData(365 * 86_400_000L, 86400)]
    public void Chart_bucket_choice(long span, int bucket) => Assert.Equal(bucket, ReportModelBuilder.ChooseBucket(span));

    [Fact]
    public void Durations_are_localized()
    {
        Assert.Equal("2 h 05 min", Strings.En.Duration(7_500_000));
        Assert.Equal("2 sa 05 dk", Strings.Tr.Duration(7_500_000));
        Assert.Equal("42 sn", Strings.Tr.Duration(42_000));
        Assert.Equal("1 d 3 h", Strings.En.Duration(97_200_000));
    }
}
