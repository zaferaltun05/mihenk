using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Toolbox.Core.Certificates;
using Toolbox.Core.Firewall;
using Toolbox.Core.IpPlan;
using Toolbox.Core.Network;

namespace Toolbox.Core.Tests;

public class NetworkTests
{
    [Fact]
    public async Task A_server_that_hangs_up_is_reported_in_plain_words()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var server = Task.Run(async () => { using var t = await listener.AcceptTcpClientAsync(); await t.GetStream().ReadExactlyAsync(new byte[16]); t.LingerState = new LingerOption(true, 0); });
        var seen = await CertificateCheck.ServerAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, DateTime.UtcNow, default);
        await server;
        Assert.Equal(["unreachable"], seen.Problems);
        Assert.Equal("closed", seen.Error);
    }

    private static readonly DateTime Now = DateTime.Now;

    private static X509Certificate2 Make(int bits = 2048, int days = 100, string name = "localhost")
    {
        using var key = RSA.Create(bits);
        var ask = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(name);
        ask.CertificateExtensions.Add(names.Build());
        using var c = ask.CreateSelfSigned(Now.AddDays(-400), Now.AddDays(days));
        return X509CertificateLoader.LoadPkcs12(c.Export(X509ContentType.Pkcs12), null, X509KeyStorageFlags.Exportable);
    }

    [Fact]
    public void Says_what_is_wrong_with_a_certificate()
    {
        IReadOnlyList<string> Problems(int bits, int days) { using var c = Make(bits, days); return CertificateCheck.Describe(c, "file", "x", Now).Problems; }
        Assert.Empty(Problems(2048, 100));
        Assert.Equal(["soon"], Problems(2048, 10));
        Assert.Equal(["expired", "weakKey"], Problems(1024, -2));
    }

    [Fact]
    public void Reads_certificate_files_and_needs_the_password()
    {
        using var dir = new TempDir();
        using var c = Make();
        File.WriteAllBytes(dir["a.pfx"], c.Export(X509ContentType.Pkcs12, "secret"));
        File.WriteAllText(dir["b.pem"], c.ExportCertificatePem() + "\n" + c.ExportCertificatePem());
        File.WriteAllBytes(dir["c.cer"], c.RawData);
        Assert.True(CertificateCheck.File(dir["a.pfx"], "secret", Now).Single().HasPrivateKey);
        Assert.ThrowsAny<CryptographicException>(() => CertificateCheck.File(dir["a.pfx"], "wrong", Now));
        Assert.Equal(2, CertificateCheck.File(dir["b.pem"], null, Now).Count);
        Assert.Equal(["localhost"], CertificateCheck.File(dir["c.cer"], null, Now).Single().Names);
    }

    [Fact]
    public async Task Looks_at_the_certificate_of_a_server()
    {
        using var c = Make(days: 5);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () => { using var t = await listener.AcceptTcpClientAsync(); await using var s = new SslStream(t.GetStream()); await s.AuthenticateAsServerAsync(c); });
        var seen = await CertificateCheck.ServerAsync("127.0.0.1", port, Now, default);
        await server;
        Assert.Equal(["soon", "otherName", "notTrusted"], seen.Problems);
        listener.Stop();
        Assert.Equal(["unreachable"], (await CertificateCheck.ServerAsync("127.0.0.1", port, Now, default)).Problems);
    }

    [Fact]
    public void Understands_addresses_and_writes_a_calendar()
    {
        Assert.Equal(("example.com", 443), CertificateCheck.Endpoint("https://example.com/path"));
        Assert.Equal(("dc1", 636), CertificateCheck.Endpoint("dc1:636"));
        Assert.Null(CertificateCheck.Endpoint("a b"));
        using var c = Make(days: 60);
        var info = CertificateCheck.Describe(c, "file", "x", Now);
        var text = CertificateCheck.Calendar([info], Now, _ => "Bitiyor, " + new string('ş', 80));
        Assert.Contains($"DTSTART;VALUE=DATE:{info.Until.AddDays(-14):yyyyMMdd}", text);
        Assert.Contains("Bitiyor\\, ", text);
        Assert.All(text.Split("\r\n"), l => Assert.True(System.Text.Encoding.UTF8.GetByteCount(l) <= 75));
    }

    [Theory]
    [InlineData("10.0.0.77/24", "10.0.0.0/24", 254)]
    [InlineData("192.168.1.0 255.255.255.128", "192.168.1.0/25", 126)]
    [InlineData("10.0.0.4/31", "10.0.0.4/31", 2)]
    [InlineData("0.0.0.0/0", "0.0.0.0/0", 4294967294)]
    public void Calculates_networks(string text, string shown, long usable)
    {
        var n = Subnet.Parse(text)!.Value;
        Assert.Equal((shown, usable), (n.ToString(), n.Usable));
    }

    [Fact]
    public void Rejects_broken_networks_and_splits_good_ones()
    {
        Assert.All(["10.0.0.0/33", "10.0.0/24", "10.0.0.0 255.0.255.0", "x", "::1/64", "10.0.0.0/+8"], t => Assert.Null(Subnet.Parse(t)));
        Assert.Equal(["255.255.255.0/26", "255.255.255.64/26", "255.255.255.128/26", "255.255.255.192/26"], Subnet.Parse("255.255.255.0/24")!.Value.Split(26).Select(s => s.ToString()));
    }

    private static PlannedNetwork Net(string id, string cidr, int? vlan = null, string? gateway = null, params Reservation[] r) => new(id, id, cidr, vlan, gateway, null, r);

    [Fact]
    public void Finds_mistakes_in_a_plan_and_keeps_it_in_files()
    {
        IReadOnlyList<PlannedNetwork> plan = [Net("a", "10.0.0.0/23", 10, "10.0.0.1", new("10.0.0.2", "pc"), new("10.0.0.2", "tv"), new("10.0.9.1", "x")), Net("b", "10.0.1.0/24", 10, "10.0.2.1"), Net("c", "10.1.0.0/24", 20)];
        Assert.Equal(["a overlap", "a sameVlan", "a addressOutside", "a addressTwice", "b overlap", "b sameVlan", "b gatewayOutside"], PlanStore.Check(plan).Select(p => $"{p.NetworkId} {p.Code}"));
        Assert.Equal("10.0.0.3", PlanStore.NextFree(plan[0]));
        using var dir = new TempDir();
        var store = new PlanStore(dir["plan.json"]);
        store.Save(plan.Reverse());
        Assert.Equal(["a", "b", "c"], store.Load().Select(n => n.Id));
        var back = PlanStore.FromCsv(PlanStore.ToCsv([plan[0] with { Name = "=cmd;\"x\"" }]));
        Assert.Equal(("=cmd;\"x\"", 3, 10), (back[0].Name, back[0].Reservations.Count, back[0].Vlan));
        Assert.Contains("\"'=cmd;", PlanStore.ToCsv([plan[0] with { Name = "=cmd;\"x\"" }]));
    }

    private static readonly IpSettings Fixed = new(false, "192.168.5.20", 24, "192.168.5.1", false, ["1.1.1.1", "9.9.9.9"]), Automatic = new(true, null, 24, null, true, []);

    [Fact]
    public void Only_plain_addresses_reach_the_network_commands()
    {
        Assert.Equal(["interface ipv4 set address name=7 source=static address=192.168.5.20 mask=255.255.255.0 gateway=192.168.5.1", "interface ipv4 set dnsservers name=7 source=static address=1.1.1.1 validate=no", "interface ipv4 add dnsservers name=7 address=9.9.9.9 index=2 validate=no"], ProfileScript.Commands(7, Fixed));
        Assert.Equal("badGateway", (Fixed with { Gateway = "192.168.6.1" }).Problem());
        Assert.Equal("badAddress", (Fixed with { Address = "192.168.5.255" }).Problem());
        Assert.Equal("badDns", (Fixed with { Dns = ["1.1.1.1'; calc"] }).Problem());
        Assert.Throws<ArgumentException>(() => ProfileScript.Commands(7, Fixed with { Address = "1.2.3.4'; calc" }));
    }

    [Theory]
    [InlineData("$true", "0", "exit 0", 3)]
    [InlineData("$false", "0", "skipped 0", 5)] // no router: three new lines, then the two earlier ones
    [InlineData("$true", "1", "skipped 0", 3)] // the first command fails: straight back, where the DHCP lines may fail
    public void Puts_the_old_network_settings_back_when_the_router_is_silent(string router, string exit, string outcome, int calls)
    {
        using var dir = new TempDir();
        File.WriteAllText(dir["netsh.cmd"], $"@echo %*>>\"{dir["log"]}\"\r\n@exit /b {exit}\r\n");
        var script = ProfileScript.Build(7, Fixed, Automatic, true, $"'{dir["netsh.cmd"]}'", router).Replace("$i -lt 20", "$i -lt 1");
        Assert.Equal(outcome, Run("$w = New-Object IO.StringWriter; $ErrorActionPreference = 'Stop'\n" + script + "$r"));
        Assert.Equal(calls, File.ReadAllLines(dir["log"]).Length);
    }

    [Fact]
    public void The_router_test_is_valid_and_finds_nothing_on_a_made_up_adapter()
    {
        foreach (var s in new[] { Fixed, Automatic })
        {
            var script = ProfileScript.Build(999999, s, Automatic, true);
            var test = script.Split("$ok = ")[2].Split(" }\n")[0];
            Assert.Equal("False", Run(test));
        }
    }

    private static string Run(string script)
    {
        using var p = Process.Start(new ProcessStartInfo("powershell.exe") { ArgumentList = { "-NoProfile", "-NonInteractive", "-Command", script }, RedirectStandardOutput = true, CreateNoWindow = true })!;
        var text = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return text.Trim();
    }

    private const string Raw = "v2.33|Action=Allow|Active=TRUE|Dir=In|Protocol=6|Profile=Private|Profile=Domain|LPort=80|LPort=443|App=C:\\Gone\\a.exe|Name=@x.dll,-1|EmbedCtxt=Mihenk|";

    [Fact]
    public void Reads_firewall_rules()
    {
        var r = FirewallRules.Parse("{A-1}", Raw, _ => false, s => s == "@x.dll,-1" ? "Shown" : s)!;
        Assert.Equal(("Shown", true, true, true, "TCP", "80, 443", "Private, Domain", true, true), (r.Name, r.Inbound, r.Allow, r.Enabled, r.Protocol, r.Ports, r.Profiles, r.Dead, r.Own));
        Assert.False(FirewallRules.Parse("x", Raw.Replace("C:\\Gone\\a.exe", "System"), _ => false, s => s)!.Dead);
        Assert.True(FirewallRules.Parse("CoreNet-DNS-Out-UDP", Raw, _ => true, s => s)!.Locked);
        Assert.Null(FirewallRules.Parse("x", "", _ => true, s => s));
        Assert.Equal("Some.App", FirewallRules.PackageName("@{Some.App_1.0_x64__a?ms-resource://Some.App/x}"));
        Assert.NotEmpty(FirewallRules.Read());
        Assert.Equal(["Public"], FirewallRules.SwitchedOff(6, kind => kind == 2));
        Assert.Empty(FirewallRules.SwitchedOff(2, kind => kind == 2));
        FirewallRules.SwitchedOff(); // the real state differs by computer, reading it must work
    }

    [Fact]
    public void Firewall_scripts_take_no_foreign_text()
    {
        FirewallRule Rule(string id, bool locked = false, bool own = false) => new(id, "n", true, true, true, null, null, null, "TCP", null, null, "*", false, locked, own);
        Assert.StartsWith("Set-NetFirewallRule -Name '{A-1}','vm-x' -Enabled False", FirewallScript.Switch([Rule("{A-1}"), Rule("vm-x")], false));
        Assert.All(["*", "a'b", "a\u2019b", "a;b", "a$b", ""], id => Assert.Throws<ArgumentException>(() => FirewallScript.Switch([Rule(id)], false)));
        Assert.Throws<ArgumentException>(() => FirewallScript.Switch([Rule("CoreNet-X", locked: true)], false));
        Assert.Throws<ArgumentException>(() => FirewallScript.Remove(Rule("{A}")));
        using var dir = new TempDir();
        var odd = dir["it\u2019s 'x'; calc.exe"];
        File.WriteAllText(odd, "");
        var script = FirewallScript.Block(odd);
        Assert.DoesNotContain("calc", script);
        Assert.Equal(odd, Run("[Console]::OutputEncoding = [Text.Encoding]::UTF8\n" + script.Split('\n')[0] + "\n$p").Replace("â€™", "\u2019").Replace("ÔÇÖ", "\u2019"));
        Assert.Throws<ArgumentException>(() => FirewallScript.Block(Path.Combine(Environment.SystemDirectory, "svchost.exe")));
    }
}
