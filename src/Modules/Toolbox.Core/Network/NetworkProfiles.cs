using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using Toolbox.Core.IpPlan;

namespace Toolbox.Core.Network;

/// <param name="Prefix">Length of the subnet mask, 24 for 255.255.255.0.</param>
public sealed record IpSettings(bool AutomaticAddress, string? Address, int Prefix, string? Gateway, bool AutomaticDns, IReadOnlyList<string> Dns)
{
    /// <summary>A code for the interface, or null when Windows can use these settings.</summary>
    public string? Problem()
    {
        if (!AutomaticAddress)
        {
            if (Subnet.Ip(Address) is not { } ip || ip >> 24 is 0 or 127 or >= 224) return "badAddress";
            if (Prefix is < 1 or > 30) return "badMask";
            var net = Subnet.Parse($"{Address!.Trim()}/{Prefix}")!.Value;
            if (ip == net.Address || ip == net.Last) return "badAddress";
            if (!string.IsNullOrWhiteSpace(Gateway) && (Subnet.Ip(Gateway) is not { } g || !net.Contains(g) || g == ip)) return "badGateway";
        }
        else if (Dns.Count == 0 && !AutomaticDns) return "badDns";
        return !AutomaticDns && (Dns.Count > 2 || Dns.Any(d => Subnet.Ip(d) is null)) ? "badDns" : null;
    }
}

public sealed record NetworkProfile(string Id, string Name, IpSettings Settings);

/// <param name="Several">More than one IPv4 address is set; a profile would drop the others.</param>
public sealed record Adapter(int Index, string Name, string Description, bool Connected, bool Wireless, bool Several, IpSettings Settings);

public static class Adapters
{
    public static IReadOnlyList<Adapter> Read() => [.. NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.GigabitEthernet && n.Supports(NetworkInterfaceComponent.IPv4))
        .Select(Describe).OfType<Adapter>().OrderByDescending(a => a.Connected).ThenBy(a => a.Name)];

    private static Adapter? Describe(NetworkInterface n)
    {
        try
        {
            var ip = n.GetIPProperties();
            var v4 = ip.UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork).ToList();
            var main = v4.FirstOrDefault(a => !a.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal)) ?? v4.FirstOrDefault();
            var v4Info = ip.GetIPv4Properties();
            // Windows keeps the DNS servers a person typed in apart from those the network handed out.
            using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{n.Id}");
            var typed = (key?.GetValue("NameServer") as string ?? "").Split([',', ' '], StringSplitOptions.RemoveEmptyEntries);
            var dns = typed.Length > 0 ? typed : [.. ip.DnsAddresses.Where(d => d.AddressFamily == AddressFamily.InterNetwork).Select(d => d.ToString())];
            return new(v4Info.Index, n.Name, n.Description, n.OperationalStatus == OperationalStatus.Up, n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211, v4.Count > 1,
                new(v4Info.IsDhcpEnabled, main?.Address.ToString(), main?.PrefixLength ?? 24, ip.GatewayAddresses.Select(g => g.Address).FirstOrDefault(g => g.AddressFamily == AddressFamily.InterNetwork && !g.Equals(IPAddress.Any))?.ToString(),
                    typed.Length == 0, [.. dns.Where(d => Subnet.Ip(d) is not null).Take(2)]));
        }
        catch (NetworkInformationException) { return null; } // the adapter was removed while reading
    }
}

public sealed class ProfileStore(string path)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public IReadOnlyList<NetworkProfile> Load() => File.Exists(path) ? JsonSerializer.Deserialize<List<NetworkProfile>>(File.ReadAllText(path), Json) ?? [] : [];

    public IReadOnlyList<NetworkProfile> Save(IEnumerable<NetworkProfile> profiles)
    {
        List<NetworkProfile> list = [.. profiles.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)];
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".new", JsonSerializer.Serialize(list, Json));
        File.Move(path + ".new", path, true);
        return list;
    }
}

/// <summary>
/// The part that runs with administrator rights. Every value in it is a number or an address this class has parsed
/// and written out again, so text from the page never reaches the script.
/// </summary>
public static class ProfileScript
{
    private const string Netsh = @"([Environment]::SystemDirectory + '\netsh.exe')";

    /// <summary>What Windows will be told, for the confirmation window.</summary>
    public static IReadOnlyList<string> Commands(int adapter, IpSettings s)
    {
        if (adapter <= 0) throw new ArgumentOutOfRangeException(nameof(adapter));
        if (s.Problem() is { } problem) throw new ArgumentException(problem);
        static string A(string? ip) => Subnet.Text(Subnet.Ip(ip)!.Value);
        var list = new List<string>
        {
            s.AutomaticAddress ? $"interface ipv4 set address name={adapter} source=dhcp"
                : $"interface ipv4 set address name={adapter} source=static address={A(s.Address)} mask={Subnet.Text(new Subnet(0, s.Prefix).Mask)} gateway={(string.IsNullOrWhiteSpace(s.Gateway) ? "none" : A(s.Gateway))}",
        };
        if (s.AutomaticDns) list.Add($"interface ipv4 set dnsservers name={adapter} source=dhcp");
        else if (s.Dns.Count == 0) list.Add($"interface ipv4 set dnsservers name={adapter} source=static address=none");
        for (var i = 0; !s.AutomaticDns && i < s.Dns.Count; i++)
            list.Add(i == 0 ? $"interface ipv4 set dnsservers name={adapter} source=static address={A(s.Dns[0])} validate=no" : $"interface ipv4 add dnsservers name={adapter} address={A(s.Dns[i])} index={i + 1} validate=no");
        return list;
    }

    /// <summary>
    /// Applies the settings and, with <paramref name="guard"/>, looks for the router for twenty seconds. When it does not
    /// show up, the earlier settings are put back in the same run, because the network needed to ask again may be gone.
    /// </summary>
    public static string Build(int adapter, IpSettings next, IpSettings before, bool guard, string netsh = Netsh, string? routerTest = null)
    {
        var text = new StringBuilder();
        // Setting DHCP twice counts as an error for netsh; those lines may fail.
        text.Append("$n = ").Append(netsh).Append("\nfunction Step($a, $may) { $o = & $n $a.Split(' ') | Out-String; if ($LASTEXITCODE -ne 0 -and -not $may) { throw $o.Trim() } }\n");
        static string Lines(int adapter, IpSettings s) => string.Concat(Commands(adapter, s).Select(c => $"Step '{c}' ${(c.EndsWith("source=dhcp", StringComparison.Ordinal) ? "true" : "false")}\n"));
        var back = before.Problem() is null ? Lines(adapter, before) : null;
        if (back is null) return text.Append(Lines(adapter, next)).Append("$r = 'exit 0'\n").ToString();
        text.Append("$ok = $false\ntry {\n").Append(Lines(adapter, next));
        if (guard && (next.AutomaticAddress || !string.IsNullOrWhiteSpace(next.Gateway))) text.Append("for ($i = 0; $i -lt 20 -and -not $ok; $i++) { Start-Sleep 1; $ok = ").Append(routerTest ?? RouterTest(adapter, next)).Append(" }\n");
        else text.Append("$ok = $true\n");
        text.Append("} catch { $w.WriteLine($_.Exception.Message) }\nif ($ok) { $r = 'exit 0' } else {\n").Append(back).Append("$r = 'skipped 0' }\n");
        return text.ToString();
    }

    /// <summary>A router may ignore ping, but it always answers the address question that comes before it.</summary>
    private static string RouterTest(int adapter, IpSettings s) =>
        "[bool]$(" + (s.AutomaticAddress ? $"$g = (Get-NetRoute -InterfaceIndex {adapter} -DestinationPrefix '0.0.0.0/0' -ErrorAction SilentlyContinue | Select-Object -First 1).NextHop" : $"$g = '{Subnet.Text(Subnet.Ip(s.Gateway)!.Value)}'")
        + $"; if ($g) {{ try {{ [void](New-Object Net.NetworkInformation.Ping).Send($g, 800) }} catch {{ }}; Get-NetNeighbor -InterfaceIndex {adapter} -IPAddress $g -ErrorAction SilentlyContinue | Where-Object {{ $_.State -in 'Reachable', 'Stale', 'Delay', 'Probe', 'Permanent' }} }})";
}
