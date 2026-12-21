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
        return str;
    }
}
