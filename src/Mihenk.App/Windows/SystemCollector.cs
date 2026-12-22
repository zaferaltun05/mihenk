using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using HelpdeskKit.Core.Models;

namespace Mihenk.App.Windows;

public static class SystemCollector
{
    public static SystemSnapshot Collect()
    {
        var uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
        string uptimeFmt = $"{(int)uptime.TotalDays}d {uptime.Hours}h {uptime.Minutes}m";

        var drives = new List<DriveSummary>();
        foreach (var d in DriveInfo.GetDrives())
        {
            if (!d.IsReady) continue;
            double totalGb = Math.Round(d.TotalSize / 1_073_741_824.0, 1);
            double freeGb = Math.Round(d.AvailableFreeSpace / 1_073_741_824.0, 1);
            double usedPct = totalGb > 0 ? Math.Round((1.0 - freeGb / totalGb) * 100.0, 1) : 0;
            drives.Add(new DriveSummary(d.Name, d.DriveFormat, totalGb, freeGb, usedPct));
        }

        var adapters = new List<AdapterSummary>();
        var dnsSet = new List<string>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            var ip = nic.GetIPProperties();
            var v4 = ip.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString() ?? "—";
            var gw = ip.GatewayAddresses.FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString() ?? "—";
            string rawMac = nic.GetPhysicalAddress().ToString();
            string mac = rawMac.Length == 12
                ? string.Join(":", Enumerable.Range(0, 6).Select(i => rawMac.Substring(i * 2, 2)))
                : "—";

            foreach (var dns in ip.DnsAddresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork))
            {
                string ds = dns.ToString();
                if (!dnsSet.Contains(ds)) dnsSet.Add(ds);
            }

            adapters.Add(new AdapterSummary(nic.Name, nic.NetworkInterfaceType.ToString(), nic.OperationalStatus.ToString(), v4, mac, gw));
        }

        var probe = new Uri("https://example.com/");
        string? proxyStr = null;
        if (HttpClient.DefaultProxy is not null && !HttpClient.DefaultProxy.IsBypassed(probe))
        {
            var pUri = HttpClient.DefaultProxy.GetProxy(probe);
            if (pUri is not null && pUri != probe) proxyStr = NetCheck.Core.Checks.ProxyCheck.DisplayAddress(pUri.ToString(), redact: false); // never the user name and password
        }

        return new SystemSnapshot
        {
            CollectedAtUtc = DateTimeOffset.UtcNow,
            OsDescription = RuntimeInformation.OSDescription,
            OsArchitecture = RuntimeInformation.OSArchitecture.ToString(),
            MachineName = Environment.MachineName,
            UserName = Environment.UserName,
            UptimeFormatted = uptimeFmt,
            ProcessorCount = Environment.ProcessorCount,
            DotNetVersion = Environment.Version.ToString(),
            Drives = drives,
            Adapters = adapters,
            DnsServers = dnsSet,
            ActiveProxy = proxyStr
        };
    }

    /// <summary>Command line tools write in the old DOS code page of the Windows language (857 for Turkish), not in UTF-8.</summary>
    private static readonly Encoding ConsoleText = CodePagesEncodingProvider.Instance.GetEncoding(GetOEMCP()) ?? Encoding.UTF8;

    [DllImport("kernel32.dll")]
    private static extern int GetOEMCP();

    public static ActionRunResult RunQuickAction(string actionId)
    {
        var (exe, args, admin) = actionId switch
        {
            "displaydns" => ("ipconfig.exe", "/all", false),
            "netstat" => ("netstat.exe", "-ano", false),
            "winsock" => ("netsh.exe", "winsock reset", true),
            _ => throw new InvalidOperationException($"Unknown action: {actionId}")
        };

        exe = Path.Combine(Environment.SystemDirectory, exe); // never a file of the same name from elsewhere
        if (admin)
        {
            try
            {
                using var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true, Verb = "runas" });
                p?.WaitForExit(10000);
                return new ActionRunResult(actionId, p?.ExitCode == 0, p?.ExitCode ?? -1, "");
            }
            catch (Exception ex)
            {
                return new ActionRunResult(actionId, false, -1, ex.Message);
            }
        }

        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo(exe, args)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = ConsoleText,
                StandardErrorEncoding = ConsoleText,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };
        proc.Start();
        string output = proc.StandardOutput.ReadToEnd() + proc.StandardError.ReadToEnd();
        proc.WaitForExit(10000);
        return new ActionRunResult(actionId, proc.ExitCode == 0, proc.ExitCode, output.Trim());
    }
}
