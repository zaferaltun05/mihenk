using InternetEvidence.Core.Models;
using InternetEvidence.Core.Monitoring;

namespace InternetEvidence.Core.Tests;

public class ClassifierTests
{
    private static ClassifiedSample Icmp(bool ok) => new(TargetKind.Icmp, TargetRole.Internet, ok);
    private static ClassifiedSample Dns(bool ok) => new(TargetKind.Dns, TargetRole.Internet, ok);
    private static ClassifiedSample LocalDns(bool ok) => new(TargetKind.Dns, TargetRole.Local, ok);

    private static ConnectionState Classify(GatewayStatus gw, params ClassifiedSample[] s) =>
        StateClassifier.Classify(true, gw, s);

    [Fact]
    public void All_ok_is_online() =>
        Assert.Equal(ConnectionState.Online, Classify(GatewayStatus.Ok, Icmp(true), Icmp(true), Dns(true)));

    [Fact]
    public void Single_failing_target_is_never_an_outage_state() =>
        Assert.Equal(ConnectionState.Degraded, Classify(GatewayStatus.Ok, Icmp(false), Icmp(true), Dns(true)));

    [Fact]
    public void All_internet_failed_with_gateway_ok_is_internet_down() =>
        Assert.Equal(ConnectionState.InternetDown, Classify(GatewayStatus.Ok, Icmp(false), Icmp(false), Dns(false)));

    [Fact]
    public void All_failed_with_verified_gateway_failing_is_local_down() =>
        Assert.Equal(ConnectionState.LocalDown, Classify(GatewayStatus.Fail, Icmp(false), Dns(false)));

    [Fact]
    public void Unverified_gateway_never_yields_local_down() =>
        Assert.Equal(ConnectionState.InternetDown, Classify(GatewayStatus.Unknown, Icmp(false), Dns(false)));

    [Fact]
    public void Icmp_ok_but_all_dns_failed_is_dns_down() =>
        Assert.Equal(ConnectionState.DnsDown, Classify(GatewayStatus.Ok, Icmp(true), Dns(false), Dns(false)));

    [Fact]
    public void Local_dns_answering_from_cache_does_not_mask_an_internet_outage() =>
        Assert.Equal(ConnectionState.InternetDown, Classify(GatewayStatus.Ok, Icmp(false), Dns(false), LocalDns(true)));

    [Fact]
    public void No_internet_targets_is_unknown() =>
        Assert.Equal(ConnectionState.Unknown, Classify(GatewayStatus.Ok, LocalDns(true)));

    [Fact]
    public void No_network_is_no_network() =>
        Assert.Equal(ConnectionState.NoNetwork, StateClassifier.Classify(false, GatewayStatus.Unknown, [Icmp(false)]));

    [Fact]
    public void Missing_gateway_alone_is_not_no_network() // e.g. VPN tunnel without a gateway
        => Assert.Equal(ConnectionState.Online, StateClassifier.Classify(true, GatewayStatus.Unknown, [Icmp(true)]));

    [Fact]
    public void Gateway_becomes_verified_after_first_reply_and_resets_on_address_change()
    {
        var v = new GatewayVerifier();
        Assert.Equal(GatewayStatus.Unknown, v.Evaluate("192.0.2.1", false));
        Assert.Equal(GatewayStatus.Ok, v.Evaluate("192.0.2.1", true));
        Assert.Equal(GatewayStatus.Fail, v.Evaluate("192.0.2.1", false));
        Assert.Equal(GatewayStatus.Unknown, v.Evaluate("192.0.2.254", false));
        Assert.Equal(GatewayStatus.Unknown, v.Evaluate(null, null));
    }
}
