using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using InternetEvidence.Core.Models;

namespace InternetEvidence.Core.Probes;

public readonly record struct PingOutcome(bool Ok, double? RttMs, ProbeError? Error);

public interface IPinger
{
    Task<PingOutcome> PingAsync(IPAddress address, int timeoutMs, CancellationToken ct);
}

/// <summary>
/// ICMP echo via the OS (IcmpSendEcho2 on Windows, no admin rights needed). RTT is the value
/// reported by the OS — the same number Windows <c>ping.exe</c> shows (1 ms resolution).
/// </summary>
public sealed class SystemPinger : IPinger
{
    private static readonly byte[] Payload = new byte[32];

    public async Task<PingOutcome> PingAsync(IPAddress address, int timeoutMs, CancellationToken ct)
    {
        using var ping = new Ping();
        try
        {
            var reply = await ping.SendPingAsync(address, TimeSpan.FromMilliseconds(timeoutMs), Payload, null, ct)
                                  .ConfigureAwait(false);
            return Map(reply.Status, reply.RoundtripTime);
        }
        catch (PingException ex) when (ex.InnerException is SocketException se)
        {
            return new(false, null, se.SocketErrorCode is SocketError.NetworkUnreachable or SocketError.HostUnreachable
                or SocketError.NetworkDown ? ProbeError.NoNetwork : ProbeError.SendFailed);
        }
        catch (PingException)
        {
            return new(false, null, ProbeError.SendFailed);
        }
    }

    internal static PingOutcome Map(IPStatus status, long rtt) => status switch
    {
        IPStatus.Success => new(true, rtt, null),
        IPStatus.TimedOut => new(false, null, ProbeError.Timeout),
        IPStatus.DestinationHostUnreachable or IPStatus.DestinationNetworkUnreachable
            or IPStatus.DestinationUnreachable or IPStatus.DestinationProtocolUnreachable
            or IPStatus.DestinationPortUnreachable or IPStatus.DestinationProhibited
            => new(false, null, ProbeError.Unreachable),
        IPStatus.TtlExpired or IPStatus.TimeExceeded or IPStatus.TtlReassemblyTimeExceeded
            => new(false, null, ProbeError.TtlExpired),
        IPStatus.BadRoute or IPStatus.NoResources => new(false, null, ProbeError.NoNetwork),
        _ => new(false, null, ProbeError.SendFailed),
    };
}

public readonly record struct DnsOutcome(byte[]? Reply, double? RttMs, ProbeError? Error);

public interface IDnsTransport
{
    Task<DnsOutcome> QueryAsync(IPEndPoint server, byte[] query, int timeoutMs, CancellationToken ct);
}

/// <summary>Sends one UDP datagram and waits for the matching reply (by transaction id).</summary>
public sealed class UdpDnsTransport : IDnsTransport
{
    public async Task<DnsOutcome> QueryAsync(IPEndPoint server, byte[] query, int timeoutMs, CancellationToken ct)
    {
        using var udp = new UdpClient(server.AddressFamily);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(timeoutMs);
        try
        {
            udp.Connect(server);
            var sw = Stopwatch.StartNew();
            await udp.SendAsync(query, timeout.Token).ConfigureAwait(false);
            while (true)
            {
                var res = await udp.ReceiveAsync(timeout.Token).ConfigureAwait(false);
                if (res.Buffer.Length >= 2 && res.Buffer[0] == query[0] && res.Buffer[1] == query[1])
                    return new(res.Buffer, sw.Elapsed.TotalMilliseconds, null);
                // A stray datagram with another id: keep waiting until the timeout.
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new(null, null, ProbeError.Timeout);
        }
        catch (SocketException se)
        {
            return new(null, null, se.SocketErrorCode switch
            {
                SocketError.NetworkUnreachable or SocketError.NetworkDown => ProbeError.NoNetwork,
                SocketError.HostUnreachable or SocketError.ConnectionRefused or SocketError.ConnectionReset => ProbeError.Unreachable,
                _ => ProbeError.SendFailed,
            });
        }
    }
}

public sealed record NetworkSnapshot(bool NetworkAvailable, IPAddress? Gateway, IReadOnlyList<IPAddress> DnsServers)
{
    public static readonly NetworkSnapshot None = new(false, null, []);
}

public interface INetworkInfo
{
    NetworkSnapshot GetSnapshot();
}

/// <summary>
/// Finds the interface Windows would use to reach the internet (route lookup via a connected UDP
/// socket — no packet is sent), then its IPv4 default gateway and DNS servers. If that interface has
/// no gateway (typical for VPN tunnels), the gateway of another active physical interface is used.
/// </summary>
public sealed class SystemNetworkInfo : INetworkInfo
{
    private static readonly IPEndPoint RouteProbe = new(IPAddress.Parse("1.1.1.1"), 53);

    public NetworkSnapshot GetSnapshot()
    {
        if (!NetworkInterface.GetIsNetworkAvailable()) return NetworkSnapshot.None;

        IPAddress? localIp;
        try
        {
            using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            s.Connect(RouteProbe);
            localIp = (s.LocalEndPoint as IPEndPoint)?.Address;
        }
        catch (SocketException)
        {
            return NetworkSnapshot.None; // no route to the internet at all
        }

        var active = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up
                        && n.NetworkInterfaceType is not NetworkInterfaceType.Loopback)
            .Select(n => (Nic: n, Props: n.GetIPProperties()))
            .ToList();

        var primary = active.FirstOrDefault(a => a.Props.UnicastAddresses.Any(u => u.Address.Equals(localIp)));
        var gateway = Ipv4Gateway(primary.Props)
                      ?? active.Where(a => a.Nic.NetworkInterfaceType is not NetworkInterfaceType.Tunnel)
                               .Select(a => Ipv4Gateway(a.Props)).FirstOrDefault(g => g is not null);

        var dns = (primary.Props ?? active.FirstOrDefault().Props)?.DnsAddresses
                  .Where(a => a.AddressFamily == AddressFamily.InterNetwork)
                  .ToList() ?? [];

        return new NetworkSnapshot(true, gateway, dns);
    }

    private static IPAddress? Ipv4Gateway(IPInterfaceProperties? props) =>
        props?.GatewayAddresses
            .Select(g => g.Address)
            .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
}
