using System.Net;
using System.Text.RegularExpressions;

namespace NetCheck.Core.Diagnostics;

public static partial class PrivacyRedactor
{
    [GeneratedRegex(@"\b([0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}\b", RegexOptions.Compiled)]
    private static partial Regex MacRegex();

    [GeneratedRegex(@"\b(?:10\.\d{1,3}\.\d{1,3}\.\d{1,3}|192\.168\.\d{1,3}\.\d{1,3}|172\.(?:1[6-9]|2\d|3[0-1])\.\d{1,3}\.\d{1,3})\b", RegexOptions.Compiled)]
    private static partial Regex PrivateIpv4Regex();

    public static string RedactText(string input, bool enabled)
    {
        if (!enabled || string.IsNullOrEmpty(input))
            return input;

        var result = MacRegex().Replace(input, "XX:XX:XX:XX:XX:XX");
        result = PrivateIpv4Regex().Replace(result, m =>
        {
            var parts = m.Value.Split('.');
            return parts.Length == 4 ? $"{parts[0]}.{parts[1]}.x.x" : "x.x.x.x";
        });
        return result;
    }

    public static string RedactIp(IPAddress ip, bool enabled)
    {
        var str = ip.ToString();
        if (!enabled) return str;

        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            var bytes = ip.GetAddressBytes();
            bool isPrivate = bytes[0] == 10
                || (bytes[0] == 192 && bytes[1] == 168)
                || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                || (bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127)
                || (bytes[0] == 169 && bytes[1] == 254);
            return isPrivate ? $"{bytes[0]}.{bytes[1]}.x.x" : str;
        }

        if (ip.IsIPv6LinkLocal || str.StartsWith("fe80", StringComparison.OrdinalIgnoreCase) || str.StartsWith("fc", StringComparison.OrdinalIgnoreCase) || str.StartsWith("fd", StringComparison.OrdinalIgnoreCase))
        {
            return "fe80::xxxx";
        }
        return SharesHomePrefix(ip) ? RedactOwnIp(ip, true) : str;
    }

    /// <summary>For an address known to belong to the user. A global IPv6 address names the household, so only the provider part stays.</summary>
    public static string RedactOwnIp(IPAddress ip, bool enabled)
    {
        if (!enabled || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6 || ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal) return RedactIp(ip, enabled);
        var b = ip.GetAddressBytes();
        return $"{b[0] << 8 | b[1]:x}:{b[2] << 8 | b[3]:x}:xxxx::xxxx";
    }

    private static bool SharesHomePrefix(IPAddress ip) =>
        System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Any(a => a.Address.AddressFamily == ip.AddressFamily && a.Address.GetAddressBytes().AsSpan(0, 6).SequenceEqual(ip.GetAddressBytes().AsSpan(0, 6)));
}
