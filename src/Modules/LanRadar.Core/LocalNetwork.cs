using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace LanRadar.Core;

/// <summary>A network this computer is directly connected to.</summary>
public sealed record LocalNetwork(string Adapter, IPAddress Address, int PrefixLength, IPAddress Gateway)
{
    /// <summary>1022 addresses. A larger network is not searched whole, only the 254 addresses around this computer.</summary>
    private const int WidestPrefix = 22;

    public bool Shortened => PrefixLength < WidestPrefix;

    public string Range => $"{ToAddress(First() - 1)}/{(Shortened ? 24 : PrefixLength)}";

    public IEnumerable<IPAddress> Hosts()
    {
        int prefix = Shortened ? 24 : PrefixLength;
        uint count = prefix >= 31 ? 0 : (1u << (32 - prefix)) - 2, first = First();
        for (uint i = 0; i < count; i++) yield return ToAddress(first + i);
    }

    /// <summary>Connected networks with a router and a private address. VPN adapters have no router of their own and are left out.</summary>
    public static IReadOnlyList<LocalNetwork> Find()
    {
        var found = new List<LocalNetwork>();
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.OperationalStatus != OperationalStatus.Up || adapter.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp) continue;
            var ip = adapter.GetIPProperties();
            var gateway = ip.GatewayAddresses.Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
            var own = ip.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork && IsPrivate(a.Address));
            if (gateway is not null && own is not null) found.Add(new(adapter.Name, own.Address, own.PrefixLength, gateway));
        }
        return found;
    }

    public static bool IsPrivate(IPAddress address)
    {
        var b = address.GetAddressBytes();
        return b.Length == 4 && (b[0] == 10 || b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 192 && b[1] == 168);
    }

    private uint First()
    {
        int prefix = Shortened ? 24 : PrefixLength;
        var b = Address.GetAddressBytes();
        uint own = (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
        return (prefix == 0 ? 0 : own & uint.MaxValue << (32 - prefix)) + 1;
    }

    private static IPAddress ToAddress(uint v) => new([(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v]);
}
