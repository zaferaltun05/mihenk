using System.Net;
using InternetEvidence.Core.Models;

namespace InternetEvidence.Core.Probes;

/// <summary>A sample plus the role the target had in this cycle (role depends on the probed address).</summary>
public sealed record CycleSample(Target Target, ProbeResult Result, TargetRole Role);

/// <summary>Probes all given targets concurrently for one cycle.</summary>
public sealed class ProbeRunner(IPinger pinger, IDnsTransport dns, IHostResolver resolver)
{
    public const string DefaultDnsQueryName = "example.com";
    private int _dnsId = Random.Shared.Next(ushort.MaxValue);

    public async Task<IReadOnlyList<CycleSample>> RunAsync(
        IReadOnlyList<Target> targets, NetworkSnapshot net, long ts, int timeoutMs, CancellationToken ct)
    {
        var tasks = targets.Select(t => ProbeAsync(t, net, ts, timeoutMs, ct));
        return await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    public async Task<CycleSample> ProbeAsync(Target t, NetworkSnapshot net, long ts, int timeoutMs, CancellationToken ct)
    {
        var address = await ResolveAddressAsync(t, net, ts, ct).ConfigureAwait(false);
        if (address is null)
        {
            var error = t.Kind == TargetKind.Gateway || (t.Kind == TargetKind.Dns && t.Host is null) || !net.NetworkAvailable
                ? ProbeError.NoNetwork
                : ProbeError.ResolveFailed;
            var role = t.Kind == TargetKind.Gateway ? TargetRole.Local : GuessRole(t);
            return new(t, ProbeResult.Failure(t.Id, ts, error), role);
        }

        var roleNow = t.Kind == TargetKind.Gateway ? TargetRole.Local : AddressClassifier.RoleOf(address);
        var addr = address.ToString();

        if (!net.NetworkAvailable)
            return new(t, ProbeResult.Failure(t.Id, ts, ProbeError.NoNetwork, addr), roleNow);

        if (t.Kind == TargetKind.Dns)
        {
            var id = (ushort)Interlocked.Increment(ref _dnsId);
            var query = DnsMessage.BuildQuery(id, t.DnsQueryName ?? DefaultDnsQueryName);
            var outcome = await dns.QueryAsync(new IPEndPoint(address, 53), query, timeoutMs, ct).ConfigureAwait(false);
            if (outcome.Error is { } err) return new(t, ProbeResult.Failure(t.Id, ts, err, addr), roleNow);
            var status = DnsMessage.ParseResponse(outcome.Reply!, query);
            return status switch
            {
                DnsParseStatus.Answered => new(t, ProbeResult.Success(t.Id, ts, outcome.RttMs ?? 0, addr), roleNow),
                DnsParseStatus.ServerError => new(t, ProbeResult.Failure(t.Id, ts, ProbeError.DnsError, addr), roleNow),
                _ => new(t, ProbeResult.Failure(t.Id, ts, ProbeError.BadResponse, addr), roleNow),
            };
        }

        var ping = await pinger.PingAsync(address, timeoutMs, ct).ConfigureAwait(false);
        return ping.Ok
            ? new(t, ProbeResult.Success(t.Id, ts, ping.RttMs ?? 0, addr), roleNow)
            : new(t, ProbeResult.Failure(t.Id, ts, ping.Error ?? ProbeError.SendFailed, addr), roleNow);
    }

    private async Task<IPAddress?> ResolveAddressAsync(Target t, NetworkSnapshot net, long ts, CancellationToken ct) =>
        t switch
        {
            { Kind: TargetKind.Gateway } => net.Gateway,
            { Kind: TargetKind.Dns, Host: null } => net.DnsServers.FirstOrDefault(),
            { Host: { } host } => await resolver.ResolveAsync(host, ts, ct).ConfigureAwait(false),
            _ => null,
        };

    /// <summary>Role when no address is known: literal IPs are classified, hostnames count as internet.</summary>
    private static TargetRole GuessRole(Target t) =>
        t.Host is not null && IPAddress.TryParse(t.Host, out var ip) ? AddressClassifier.RoleOf(ip)
        : t.Host is null ? TargetRole.Local
        : TargetRole.Internet;
}
