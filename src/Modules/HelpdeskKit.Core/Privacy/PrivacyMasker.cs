using System.Text.RegularExpressions;
using HelpdeskKit.Core.Models;

namespace HelpdeskKit.Core.Privacy;

public static partial class PrivacyMasker
{
    [GeneratedRegex(@"\b([0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}\b", RegexOptions.Compiled)]
    private static partial Regex MacRegex();

    [GeneratedRegex(@"\b(?:10\.\d{1,3}\.\d{1,3}\.\d{1,3}|192\.168\.\d{1,3}\.\d{1,3}|172\.(?:1[6-9]|2\d|3[0-1])\.\d{1,3}\.\d{1,3}|100\.(?:6[4-9]|[7-9]\d|1[01]\d|12[0-7])\.\d{1,3}\.\d{1,3})\b", RegexOptions.Compiled)]
    private static partial Regex PrivateIpRegex();

    [GeneratedRegex(@"\b(?:fe80|fc[0-9a-f]{2}|fd[0-9a-f]{2}|2[0-9a-f]{3}):[0-9a-f:]+(?:%[0-9a-zA-Z]+)?\b", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex Ipv6Regex();

    [GeneratedRegex(@"(?i)(Bearer\s+[A-Za-z0-9\-._~+/]+=*|ghp_[A-Za-z0-9]{20,}|sk-[A-Za-z0-9]{16,})", RegexOptions.Compiled)]
    private static partial Regex SecretTokenRegex();

    [GeneratedRegex(@"(?i)([A-Z]:\\Users\\)([^\\/:*?""<>|\r\n]+)", RegexOptions.Compiled)]
    private static partial Regex WindowsUserPathRegex();

    public static SystemSnapshot Apply(SystemSnapshot s, MaskingOptions opt)
    {
        return s with
        {
            UserName = opt.MaskUserName ? "[REDACTED-USER]" : s.UserName,
            MachineName = opt.MaskMachineName ? "[REDACTED-HOST]" : s.MachineName,
            Adapters = s.Adapters.Select(a => a with
            {
                Ipv4 = MaskIps(a.Ipv4, opt.MaskPrivateIps),
                Gateway = MaskIps(a.Gateway, opt.MaskPrivateIps),
                Mac = opt.MaskMacAddresses ? MaskMacs(a.Mac) : a.Mac
            }).ToList(),
            DnsServers = s.DnsServers.Select(d => MaskIps(d, opt.MaskPrivateIps)).ToList()
        };
    }

    public static string MaskText(string input, MaskingOptions opt, string? userName = null, string? machineName = null)
    {
        if (string.IsNullOrEmpty(input)) return input;
        string result = SecretTokenRegex().Replace(input, "[REDACTED-TOKEN]");
        if (opt.MaskUserName)
        {
            result = WindowsUserPathRegex().Replace(result, "$1[REDACTED-USER]");
            if (!string.IsNullOrWhiteSpace(userName))
                result = result.Replace(userName, "[REDACTED-USER]", StringComparison.OrdinalIgnoreCase);
        }
        if (opt.MaskMachineName && !string.IsNullOrWhiteSpace(machineName))
            result = result.Replace(machineName, "[REDACTED-HOST]", StringComparison.OrdinalIgnoreCase);
        if (opt.MaskMacAddresses)
            result = MaskMacs(result);
        if (opt.MaskPrivateIps)
        {
            result = MaskIps(result, true);
            result = Ipv6Regex().Replace(result, "[REDACTED-IPV6]");
        }
        return result;
    }

    public static string MaskMacs(string text) =>
        string.IsNullOrEmpty(text) ? text : MacRegex().Replace(text, "XX:XX:XX:XX:XX:XX");

    public static string MaskIps(string text, bool enabled)
    {
        if (!enabled || string.IsNullOrEmpty(text)) return text;
        return PrivateIpRegex().Replace(text, m =>
        {
            var p = m.Value.Split('.');
            return p.Length == 4 ? $"{p[0]}.{p[1]}.x.x" : "x.x.x.x";
        });
    }
}
