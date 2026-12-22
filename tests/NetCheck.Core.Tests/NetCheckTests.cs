using System.Buffers.Binary;
using System.Net;
using System.Text.Json;
using NetCheck.Core.Checks;
using NetCheck.Core.Diagnostics;
using NetCheck.Core.Localization;
using NetCheck.Core.Models;
using NetCheck.Core.Reports;
using Xunit;

namespace NetCheck.Core.Tests;

public sealed class NetCheckTests
{
    [Theory]
    [InlineData("http://user:secret@proxy.local:8080/", "http://proxy.local:8080")]
    [InlineData("user:se/cr@et@proxy.local:8080", "proxy.local:8080")]
    [InlineData("http://proxy.local:8080", "http://proxy.local:8080")]
    public void ProxyCheck_DisplayAddress_DropsCredentials(string value, string expected) =>
        Assert.Equal(expected, NetCheck.Core.Checks.ProxyCheck.DisplayAddress(value, redact: false));

    [Fact]
    public void DnsWireCodec_BuildAndParseAQuery_RoundTripsCorrectly()
    {
        byte[] query = DnsWireCodec.BuildAQuery("example.com", 0x1234);
        Assert.True(query.Length > 12);
        Assert.Equal(0x1234, BinaryPrimitives.ReadUInt16BigEndian(query.AsSpan(0, 2)));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16BigEndian(query.AsSpan(4, 2))); // QDCOUNT=1

        // Construct a synthetic valid A-record response for example.com -> 192.0.2.42
        using var ms = new MemoryStream();
        ms.Write(query);
        var buf = ms.ToArray();
        // Flip QR=1, ANCOUNT=1
        buf[2] = 0x81;
        buf[3] = 0x80;
        buf[7] = 0x01;

        var answer = new byte[]
        {
            0xC0, 0x0C,             // Name pointer to offset 12
            0x00, 0x01,             // TYPE A
            0x00, 0x01,             // CLASS IN
            0x00, 0x00, 0x00, 0x3C, // TTL 60
            0x00, 0x04,             // RDLENGTH 4
            192, 0, 2, 42           // 192.0.2.42 (RFC 5737 TEST-NET-1)
        };
        var fullResp = buf.Concat(answer).ToArray();

        var parsed = DnsWireCodec.ParseResponse(fullResp, 12.5);
        Assert.Equal(0x1234, parsed.TransactionId);
        Assert.Equal(0, parsed.ResponseCode);
        Assert.Single(parsed.Addresses);
        Assert.Equal(IPAddress.Parse("192.0.2.42"), parsed.Addresses[0]);
    }

    [Theory]
    [InlineData(CheckStatus.Fail, CheckStatus.Skipped, CheckStatus.Fail, CheckStatus.Fail, CheckStatus.Fail, CheckStatus.Fail, "NO_ADAPTER")]
    [InlineData(CheckStatus.Pass, CheckStatus.Fail, CheckStatus.Fail, CheckStatus.Fail, CheckStatus.Fail, CheckStatus.Fail, "LOCAL_DOWN")]
    [InlineData(CheckStatus.Pass, CheckStatus.Pass, CheckStatus.Fail, CheckStatus.Pass, CheckStatus.Fail, CheckStatus.Fail, "DNS_BROKEN")]
    [InlineData(CheckStatus.Pass, CheckStatus.Pass, CheckStatus.Fail, CheckStatus.Fail, CheckStatus.Fail, CheckStatus.Fail, "INTERNET_DOWN")]
    [InlineData(CheckStatus.Pass, CheckStatus.Pass, CheckStatus.Pass, CheckStatus.Pass, CheckStatus.Fail, CheckStatus.Fail, "TARGET_BLOCKED")]
    [InlineData(CheckStatus.Pass, CheckStatus.Pass, CheckStatus.Pass, CheckStatus.Warn, CheckStatus.Pass, CheckStatus.Pass, "DEGRADED")]
    [InlineData(CheckStatus.Pass, CheckStatus.Pass, CheckStatus.Pass, CheckStatus.Pass, CheckStatus.Pass, CheckStatus.Pass, "HEALTHY")]
    public void VerdictEngine_ClassifiesScenariosAccurately(
        CheckStatus adapter, CheckStatus gw, CheckStatus dns, CheckStatus ping, CheckStatus tcp, CheckStatus http, string expectedCode)
    {
        var results = new List<CheckResult>
        {
            Make("adapter", adapter),
            Make("gateway", gw),
            Make("dns", dns),
            Make("ping", ping),
            Make("tcp", tcp),
            Make("http", http)
        };

        var verdictEn = VerdictEngine.Evaluate(results, DiagnosticLanguage.En);
        var verdictTr = VerdictEngine.Evaluate(results, DiagnosticLanguage.Tr);

        Assert.Equal(expectedCode, verdictEn.Code);
        Assert.Equal(expectedCode, verdictTr.Code);
        Assert.NotEmpty(verdictEn.Headline);
        Assert.NotEmpty(verdictTr.Headline);
        Assert.NotEmpty(verdictEn.NextSteps);
    }

    [Fact]
    public void PrivacyRedactor_MasksPrivateIpsAndMacs_PreservesPublic()
    {
        Assert.Equal("192.168.x.x", PrivacyRedactor.RedactIp(IPAddress.Parse("192.168.1.55"), true));
        Assert.Equal("10.0.x.x", PrivacyRedactor.RedactIp(IPAddress.Parse("10.0.4.12"), true));
        Assert.Equal("198.51.100.10", PrivacyRedactor.RedactIp(IPAddress.Parse("198.51.100.10"), true));
        Assert.Equal("MAC: XX:XX:XX:XX:XX:XX IP: 192.168.x.x",
            PrivacyRedactor.RedactText("MAC: AA:BB:CC:DD:EE:FF IP: 192.168.10.20", true));
    }

    [Fact]
    public void PingCheck_ComputeJitter_CalculatesMeanAbsoluteDifference()
    {
        Assert.Equal(0, PingCheck.ComputeJitter([20]));
        Assert.Equal(5, PingCheck.ComputeJitter([10, 15, 10, 15]));
    }

    [Fact]
    public void Localization_AllKeysHaveNonEmptyEnAndTr()
    {
        foreach (var key in Strings.AllKeys)
        {
            Assert.False(string.IsNullOrWhiteSpace(Strings.Get(key, DiagnosticLanguage.En)), $"Missing EN for {key}");
            Assert.False(string.IsNullOrWhiteSpace(Strings.Get(key, DiagnosticLanguage.Tr)), $"Missing TR for {key}");
        }
    }

    [Fact]
    public void ReportExporter_ProducesValidJsonAndHtml()
    {
        var checks = new[] { Make("adapter", CheckStatus.Pass), Make("dns", CheckStatus.Pass) };
        var report = new DiagnosticReport
        {
            ToolVersion = "1.0.0",
            GeneratedAtUtc = DateTimeOffset.UtcNow,
            OperatingSystem = "TestOS",
            TargetHost = "example.com",
            TcpPort = 443,
            Redacted = true,
            Language = "tr",
            TotalDurationMs = 123.4,
            Verdict = VerdictEngine.Evaluate(checks, DiagnosticLanguage.Tr),
            Checks = checks
        };

        string json = ReportExporter.ToJson(report);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("example.com", doc.RootElement.GetProperty("targetHost").GetString());

        string html = ReportExporter.ToHtml(report);
        Assert.Contains("<!DOCTYPE html>", html);
        Assert.Contains("example.com:443", html);
        Assert.Contains("lang=\"tr\"", html);
    }

    [Theory]
    [InlineData("example.com", true, "example.com")]
    [InlineData("https://example.com/status", true, "example.com")]
    [InlineData("192.0.2.10", true, "192.0.2.10")]
    [InlineData("", false, "")]
    [InlineData("bad host!!", false, "")]
    public void TargetValidator_NormalizesUrlsAndRejectsInvalidHosts(string raw, bool expectedOk, string expectedHost)
    {
        bool ok = TargetValidator.TryNormalize(raw, out string host, out string? err);
        Assert.Equal(expectedOk, ok);
        if (expectedOk)
        {
            Assert.Equal(expectedHost, host);
            Assert.Null(err);
        }
        else
        {
            Assert.NotNull(err);
        }
    }

    [Fact]
    public void PrivacyRedactor_MasksCgnatRangeRfc6598()
    {
        Assert.Equal("100.97.x.x", PrivacyRedactor.RedactIp(IPAddress.Parse("100.97.88.123"), true));
        Assert.Equal("100.64.x.x", PrivacyRedactor.RedactIp(IPAddress.Parse("100.64.0.1"), true));
        Assert.Equal("100.128.0.1", PrivacyRedactor.RedactIp(IPAddress.Parse("100.128.0.1"), true));
    }

    [Fact]
    public void DnsWireCodec_TruncatedPacket_ThrowsFormatException()
    {
        Assert.Throws<FormatException>(() => DnsWireCodec.ParseResponse([0x01, 0x02, 0x03], 1.0));
    }

    [Fact]
    public void VerdictEngine_IcmpBlockedButHttpsWorks_DoesNotFalseReportInternetDown()
    {
        var results = new List<CheckResult>
        {
            Make("adapter", CheckStatus.Pass),
            Make("gateway", CheckStatus.Unknown),
            Make("dns", CheckStatus.Pass),
            Make("ping", CheckStatus.Fail),
            Make("tcp", CheckStatus.Pass),
            Make("http", CheckStatus.Pass)
        };
        var v = VerdictEngine.Evaluate(results, DiagnosticLanguage.En);
        Assert.Equal("DEGRADED", v.Code);
        Assert.Equal(CheckStatus.Warn, v.OverallStatus);
    }

    [Fact]
    public void Https_ThatWorksOnTheSecondTry_IsAWarningAndNotAnOutage()
    {
        var broken = Make("http", CheckStatus.Fail) with { Details = [new("Error", "timed out")], ProbableCause = "x" };
        var worked = HttpTlsCheck.Combine(broken, Make("http", CheckStatus.Pass), DiagnosticLanguage.En, packetTool: true);
        Assert.Equal(CheckStatus.Warn, worked.Status);
        Assert.Contains("GoodbyeDPI", worked.ProbableCause);
        Assert.Contains(worked.Details, d => d.Value == "timed out");
        Assert.DoesNotContain("GoodbyeDPI", HttpTlsCheck.Combine(broken, Make("http", CheckStatus.Pass), DiagnosticLanguage.En, packetTool: false).ProbableCause);
        Assert.Equal(CheckStatus.Fail, HttpTlsCheck.Combine(broken, broken, DiagnosticLanguage.En, packetTool: false).Status);
    }

    [Fact]
    public void Traceroute_SilentRoutersAreNotAWarning()
    {
        TracerouteCheck.Hop yes = new(IPAddress.Loopback, 3, false), no = default, end = new(IPAddress.Loopback, 9, true);
        Assert.Equal((CheckStatus.Pass, 3), Pick(TracerouteCheck.Judge([yes, no, end, end], "h", DiagnosticLanguage.En)));
        Assert.Equal((CheckStatus.Unknown, 2), Pick(TracerouteCheck.Judge([no, yes, no, no], "h", DiagnosticLanguage.En)));
        Assert.Equal((CheckStatus.Fail, 0), Pick(TracerouteCheck.Judge([no, no], "h", DiagnosticLanguage.En)));
        static (CheckStatus, int) Pick((CheckStatus Status, string, int Shown) r) => (r.Status, r.Shown);
    }

    [Fact]
    public void PrivacyRedactor_MasksTheHomeIpv6Address()
    {
        var home = IPAddress.Parse("2001:db8:704:2c9e:1:2:3:4");
        Assert.Equal("2001:db8:xxxx::xxxx", PrivacyRedactor.RedactOwnIp(home, true));
        Assert.Equal(home.ToString(), PrivacyRedactor.RedactOwnIp(home, false));
        Assert.Equal("192.168.x.x", PrivacyRedactor.RedactOwnIp(IPAddress.Parse("192.168.1.1"), true));
        Assert.Equal(home.ToString(), PrivacyRedactor.RedactIp(home, true));
    }

    private static CheckResult Make(string id, CheckStatus status) => new()
    {
        Id = id,
        Name = id,
        Status = status,
        Summary = $"{id} is {status}",
        DurationMs = 10
    };
}
