using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using InternetEvidence.Core.Models;
using InternetEvidence.Core.Probes;

namespace InternetEvidence.Core.Tests;

public class DnsMessageTests
{
    [Fact]
    public void Query_has_header_rd_and_encoded_question()
    {
        var q = DnsMessage.BuildQuery(0xABCD, "example.com");
        Assert.Equal(new byte[] { 0xAB, 0xCD, 0x01, 0x00, 0, 1, 0, 0, 0, 0, 0, 0 }, q[..12]);
        Assert.Equal(new byte[] { 7, (byte)'e', (byte)'x', (byte)'a', (byte)'m', (byte)'p', (byte)'l', (byte)'e', 3, (byte)'c', (byte)'o', (byte)'m', 0, 0, 1, 0, 1 }, q[12..]);
    }

    private static byte[] Reply(byte[] query, int rcode, bool qr = true, string? questionName = null)
    {
        var question = questionName is null ? query[12..] : DnsMessage.BuildQuery(0, questionName)[12..];
        var r = new byte[12 + question.Length];
        r[0] = query[0];
        r[1] = query[1];
        r[2] = (byte)((qr ? 0x80 : 0) | 0x01);
        r[3] = (byte)(0x80 | rcode);
        r[5] = 1;
        question.CopyTo(r, 12);
        return r;
    }

    [Theory]
    [InlineData(0, DnsParseStatus.Answered)]     // NOERROR
    [InlineData(3, DnsParseStatus.Answered)]     // NXDOMAIN: the resolver still answered
    [InlineData(2, DnsParseStatus.ServerError)]  // SERVFAIL
    [InlineData(5, DnsParseStatus.ServerError)]  // REFUSED
    public void Rcode_mapping(int rcode, DnsParseStatus expected)
    {
        var q = DnsMessage.BuildQuery(7, "example.com");
        Assert.Equal(expected, DnsMessage.ParseResponse(Reply(q, rcode), q));
    }

    [Fact]
    public void Question_case_is_ignored_but_other_names_are_rejected()
    {
        var q = DnsMessage.BuildQuery(7, "example.com");
        Assert.Equal(DnsParseStatus.Answered, DnsMessage.ParseResponse(Reply(q, 0, questionName: "EXAMPLE.com"), q));
        Assert.Equal(DnsParseStatus.Mismatch, DnsMessage.ParseResponse(Reply(q, 0, questionName: "example.org"), q));
    }

    [Fact]
    public void Wrong_id_short_or_non_response_packets_are_rejected()
    {
        var q = DnsMessage.BuildQuery(7, "example.com");
        var r = Reply(q, 0);
        r[1] ^= 0xFF;
        Assert.Equal(DnsParseStatus.Mismatch, DnsMessage.ParseResponse(r, q));
        Assert.Equal(DnsParseStatus.Malformed, DnsMessage.ParseResponse(new byte[5], q));
        Assert.Equal(DnsParseStatus.Malformed, DnsMessage.ParseResponse(Reply(q, 0, qr: false), q));
    }

    [Theory]
    [InlineData("")]
    [InlineData("a..b")]
    public void Invalid_names_throw(string name) => Assert.Throws<ArgumentException>(() => DnsMessage.EncodeName(name));
}

public class AddressClassifierTests
{
    [Theory]
    [InlineData("10.0.0.1", TargetRole.Local)]
    [InlineData("172.16.5.4", TargetRole.Local)]
    [InlineData("172.32.0.1", TargetRole.Internet)]
    [InlineData("192.168.1.1", TargetRole.Local)]
    [InlineData("169.254.1.1", TargetRole.Local)]
    [InlineData("100.64.0.1", TargetRole.Local)]
    [InlineData("100.128.0.1", TargetRole.Internet)]
    [InlineData("127.0.0.1", TargetRole.Local)]
    [InlineData("1.1.1.1", TargetRole.Internet)]
    [InlineData("fe80::1", TargetRole.Local)]
    [InlineData("fd00::1", TargetRole.Local)]
    [InlineData("2606:4700:4700::1111", TargetRole.Internet)]
    [InlineData("::ffff:192.168.0.1", TargetRole.Local)]
    public void Role_from_address(string ip, TargetRole role) =>
        Assert.Equal(role, AddressClassifier.RoleOf(IPAddress.Parse(ip)));

    [Theory]
    [InlineData("1.1.1.1", true)]
    [InlineData("2606:4700::1111", true)]
    [InlineData("example.com", true)]
    [InlineData("my-host", true)]
    [InlineData("1.2.3", false)]
    [InlineData("-bad.example", false)]
    [InlineData("bad_host.example", false)]
    [InlineData("", false)]
    [InlineData("http://example.com", false)]
    [InlineData("999.1.1", false)]
    [InlineData("10.0.0", false)]
    [InlineData("router.local.", true)]
    [InlineData("1and1.de", true)]
    public void Host_validation(string host, bool valid) => Assert.Equal(valid, AddressClassifier.IsValidHost(host));
}

public class HostResolverTests
{
    [Fact]
    public async Task Literal_ip_needs_no_lookup()
    {
        var r = new HostResolver((_, _) => throw new InvalidOperationException("must not be called"));
        Assert.Equal(IPAddress.Parse("9.9.9.9"), await r.ResolveAsync("9.9.9.9", 0, default));
    }

    [Fact]
    public async Task Caches_and_falls_back_to_stale_value_when_lookup_fails()
    {
        var calls = 0;
        var fail = false;
        var r = new HostResolver((_, _) =>
        {
            calls++;
            return fail ? throw new SocketException((int)SocketError.HostNotFound) : Task.FromResult(new[] { IPAddress.Parse("203.0.113.5") });
        });

        Assert.Equal("203.0.113.5", (await r.ResolveAsync("example.com", 0, default))!.ToString());
        await r.ResolveAsync("example.com", 1000, default);
        Assert.Equal(1, calls);                                   // fresh cache hit

        fail = true;
        Assert.NotNull(await r.ResolveAsync("example.com", HostResolver.FreshMs + 1, default));  // stale kept
        Assert.Null(await r.ResolveAsync("example.com", HostResolver.StaleMs + 1, default));     // too old
    }
}

public class ProbeRunnerTests
{
    private sealed class FakePinger(Func<IPAddress, PingOutcome> f) : IPinger
    {
        public Task<PingOutcome> PingAsync(IPAddress a, int t, CancellationToken ct) => Task.FromResult(f(a));
    }

    private sealed class FakeDns(Func<byte[], DnsOutcome> f) : IDnsTransport
    {
        public Task<DnsOutcome> QueryAsync(IPEndPoint s, byte[] q, int t, CancellationToken ct) => Task.FromResult(f(q));
    }

    private static readonly NetworkSnapshot Net = new(true, IPAddress.Parse("192.168.0.1"), [IPAddress.Parse("192.168.0.1")]);

    private static Target T(long id, TargetKind kind, string? host) =>
        new() { Id = id, Kind = kind, Label = $"t{id}", Host = host, DnsQueryName = kind == TargetKind.Dns ? "example.com" : null };

    [Fact]
    public async Task Probes_every_target_and_assigns_roles()
    {
        var runner = new ProbeRunner(
            new FakePinger(a => a.ToString() == "8.8.8.8" ? new(false, null, ProbeError.Timeout) : new(true, 12, null)),
            new FakeDns(q =>
            {
                var r = (byte[])q.Clone();
                r[2] = 0x81; r[3] = 0x80;
                return new(r, 20.04, null);
            }),
            new HostResolver());

        var targets = new[] { T(1, TargetKind.Gateway, null), T(2, TargetKind.Icmp, "1.1.1.1"), T(3, TargetKind.Icmp, "8.8.8.8"), T(4, TargetKind.Dns, null), T(5, TargetKind.Dns, "1.1.1.1") };
        var res = await runner.RunAsync(targets, Net, 1000, 1000, default);

        Assert.Equal(5, res.Count);
        Assert.True(res[0].Result.Ok);
        Assert.Equal(TargetRole.Local, res[0].Role);
        Assert.Equal(TargetRole.Internet, res[1].Role);
        Assert.Equal(ProbeError.Timeout, res[2].Result.Error);
        Assert.Equal(TargetRole.Local, res[3].Role);       // system DNS on the LAN
        Assert.Equal("192.168.0.1", res[3].Result.Address);
        Assert.Equal(20.0, res[4].Result.RttMs);
        Assert.All(res, r => Assert.Equal(1000, r.Result.Ts));
    }

    [Fact]
    public async Task Missing_gateway_and_no_network_are_reported()
    {
        var runner = new ProbeRunner(new FakePinger(_ => new(true, 1, null)), new FakeDns(_ => new(null, null, ProbeError.Timeout)), new HostResolver());
        var noGw = await runner.ProbeAsync(T(1, TargetKind.Gateway, null), Net with { Gateway = null }, 0, 1000, default);
        Assert.Equal(ProbeError.NoNetwork, noGw.Result.Error);

        var down = await runner.ProbeAsync(T(2, TargetKind.Icmp, "1.1.1.1"), NetworkSnapshot.None, 0, 1000, default);
        Assert.Equal(ProbeError.NoNetwork, down.Result.Error);
        Assert.Equal(TargetRole.Internet, down.Role);
    }

    [Fact]
    public async Task Dns_server_error_is_dns_error()
    {
        var runner = new ProbeRunner(new FakePinger(_ => default), new FakeDns(q =>
        {
            var r = (byte[])q.Clone();
            r[2] = 0x81; r[3] = 0x82; // SERVFAIL
            return new(r, 5, null);
        }), new HostResolver());
        var s = await runner.ProbeAsync(T(5, TargetKind.Dns, "1.1.1.1"), Net, 0, 1000, default);
        Assert.Equal(ProbeError.DnsError, s.Result.Error);
    }

    [Theory]
    [InlineData(IPStatus.Success, null)]
    [InlineData(IPStatus.TimedOut, ProbeError.Timeout)]
    [InlineData(IPStatus.DestinationHostUnreachable, ProbeError.Unreachable)]
    [InlineData(IPStatus.TtlExpired, ProbeError.TtlExpired)]
    [InlineData(IPStatus.BadRoute, ProbeError.NoNetwork)]
    [InlineData(IPStatus.Unknown, ProbeError.SendFailed)]
    public void Ping_status_mapping(IPStatus status, ProbeError? error) =>
        Assert.Equal(error, SystemPinger.Map(status, 3).Error);
}

/// <summary>Real network smoke test. Runs only when IE_NETWORK_TESTS=1 (not in CI).</summary>
public class RealNetworkTests
{
    private static bool Enabled => Environment.GetEnvironmentVariable("IE_NETWORK_TESTS") == "1";

    [Fact]
    public async Task Probes_real_targets()
    {
        if (!Enabled) return;
        var net = new SystemNetworkInfo().GetSnapshot();
        Assert.True(net.NetworkAvailable);
        var runner = new ProbeRunner(new SystemPinger(), new UdpDnsTransport(), new HostResolver());
        var targets = new Target[]
        {
            new() { Id = 1, Kind = TargetKind.Gateway, Label = "gw" },
            new() { Id = 2, Kind = TargetKind.Icmp, Label = "cf", Host = "1.1.1.1" },
            new() { Id = 3, Kind = TargetKind.Dns, Label = "cf-dns", Host = "1.1.1.1" },
            new() { Id = 4, Kind = TargetKind.Dns, Label = "sys-dns" },
        };
        var res = await runner.RunAsync(targets, net, 0, 2000, default);
        Assert.True(res[1].Result.Ok, $"ICMP 1.1.1.1: {res[1].Result.Error}");
        Assert.True(res[2].Result.Ok, $"DNS 1.1.1.1: {res[2].Result.Error}");
    }
}
