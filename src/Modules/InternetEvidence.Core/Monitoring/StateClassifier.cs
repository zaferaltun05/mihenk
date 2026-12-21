using InternetEvidence.Core.Models;

namespace InternetEvidence.Core.Monitoring;

/// <summary>One probed target in a cycle, as seen by the classifier.</summary>
public readonly record struct ClassifiedSample(TargetKind Kind, TargetRole Role, bool Ok);

/// <summary>Implements MEASUREMENT-METHOD §3 (connection state per cycle).</summary>
public static class StateClassifier
{
    public static ConnectionState Classify(
        bool networkAvailable,
        GatewayStatus gatewayStatus,
        IReadOnlyList<ClassifiedSample> samples)
    {
        if (!networkAvailable) return ConnectionState.NoNetwork;

        int internetTotal = 0, internetOk = 0, icmpOk = 0, dnsTotal = 0, dnsOk = 0;
        foreach (var s in samples)
        {
            if (s.Role != TargetRole.Internet || s.Kind == TargetKind.Gateway) continue;
            internetTotal++;
            if (s.Ok) internetOk++;
            if (s.Kind == TargetKind.Icmp && s.Ok) icmpOk++;
            if (s.Kind == TargetKind.Dns)
            {
                dnsTotal++;
                if (s.Ok) dnsOk++;
            }
        }

        if (internetTotal == 0) return ConnectionState.Unknown;
        if (internetOk == 0)
            return gatewayStatus == GatewayStatus.Fail ? ConnectionState.LocalDown : ConnectionState.InternetDown;
        if (icmpOk > 0 && dnsTotal > 0 && dnsOk == 0) return ConnectionState.DnsDown;
        if (internetOk < internetTotal) return ConnectionState.Degraded;
        return ConnectionState.Online;
    }
}

/// <summary>
/// Tracks whether the gateway is "verified" (has replied at least once since start or since its
/// address changed). Unverified gateways are reported as <see cref="GatewayStatus.Unknown"/>.
/// </summary>
public sealed class GatewayVerifier
{
    private string? _address;
    private bool _verified;

    /// <param name="address">Current default gateway address, null if none.</param>
    /// <param name="replied">Gateway probe result; null if the gateway target is disabled.</param>
    public GatewayStatus Evaluate(string? address, bool? replied)
    {
        if (address != _address)
        {
            _address = address;
            _verified = false;
        }
        if (address is null || replied is null) return GatewayStatus.Unknown;
        if (replied.Value)
        {
            _verified = true;
            return GatewayStatus.Ok;
        }
        return _verified ? GatewayStatus.Fail : GatewayStatus.Unknown;
    }

    public void Reset()
    {
        _address = null;
        _verified = false;
    }
}
