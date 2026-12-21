using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using InternetEvidence.Core.Models;

namespace InternetEvidence.Core.Probes;

/// <summary>Derives a target's role from its address (MEASUREMENT-METHOD §1) and validates hosts.</summary>
public static partial class AddressClassifier
{
    public static TargetRole RoleOf(IPAddress address) => IsLocal(address) ? TargetRole.Local : TargetRole.Internet;

    public static bool IsLocal(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return true;

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return b[0] == 10
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 169 && b[1] == 254)
                || (b[0] == 100 && b[1] >= 64 && b[1] <= 127)   // RFC 6598 CGNAT
                || b[0] == 0;
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = ip.GetAddressBytes();
            return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || (b[0] & 0xFE) == 0xFC; // ULA fc00::/7
        }
        return false;
    }

    /// <summary>True for an IPv4/IPv6 literal or an RFC 1123 hostname (≤ 253 chars).</summary>
    public static bool IsValidHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        host = host.Trim();
        if (IPAddress.TryParse(host, out var ip))
            return ip.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6
                   && (ip.AddressFamily != AddressFamily.InterNetwork || host.Count(c => c == '.') == 3);
        return IsValidHostname(host);
    }

    /// <summary>
    /// RFC 1123 host name. A name whose last label is all digits is rejected: no top-level domain is
    /// numeric, so such input is a mistyped IPv4 address (e.g. "999.1.1"), not a name.
    /// </summary>
    public static bool IsValidHostname(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var n = name.Trim().TrimEnd('.');
        if (n.Length is 0 or > 253 || !HostnameRegex().IsMatch(n)) return false;
        return !n[(n.LastIndexOf('.') + 1)..].All(char.IsAsciiDigit);
    }

    [GeneratedRegex(@"^(?!-)[A-Za-z0-9-]{1,63}(?<!-)(\.(?!-)[A-Za-z0-9-]{1,63}(?<!-))*\.?$")]
    private static partial Regex HostnameRegex();
}
