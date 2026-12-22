using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using NetCheck.Core.Diagnostics;
using NetCheck.Core.Localization;
using NetCheck.Core.Models;

namespace NetCheck.Core.Checks;

public sealed class AdapterCheck : ICheck
{
    public string Id => "adapter";

    public Task<CheckResult> RunAsync(DiagnosticOptions options, DiagnosticContext context, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var lang = options.Language;
        var details = new List<CheckDetail>();
        var activeAdapters = new List<NetworkInterface>();

        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;

            var ipProps = nic.GetIPProperties();
            var unicast = ipProps.UnicastAddresses
                .Where(a => !IPAddress.IsLoopback(a.Address))
                .ToList();
            if (unicast.Count == 0) continue;

            activeAdapters.Add(nic);

            var v4 = unicast.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                .Select(a => PrivacyRedactor.RedactIp(a.Address, options.RedactSensitive)).ToList();
            var v6 = unicast.Where(a => a.Address.AddressFamily == AddressFamily.InterNetworkV6 && !a.Address.IsIPv6LinkLocal)
                .Select(a => PrivacyRedactor.RedactIp(a.Address, options.RedactSensitive)).ToList();

            if (v6.Count > 0) context.HasIpv6Address = true;

            var gw = ipProps.GatewayAddresses
                .Select(g => g.Address)
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));

            if (gw is not null && context.PrimaryGateway is null)
            {
                context.PrimaryGateway = gw.ToString();
            }

            foreach (var dns in ipProps.DnsAddresses)
            {
                if (dns.AddressFamily == AddressFamily.InterNetwork || !dns.IsIPv6SiteLocal)
                {
                    var dStr = dns.ToString();
                    if (!context.SystemDnsServers.Contains(dStr))
                        context.SystemDnsServers.Add(dStr);
                }
            }

            string speed = nic.Speed > 0 ? $"{nic.Speed / 1_000_000} Mbps" : "—";
            string mac = nic.GetPhysicalAddress().ToString();
            string formattedMac = mac.Length == 12
                ? string.Join(":", Enumerable.Range(0, 6).Select(i => mac.Substring(i * 2, 2)))
                : "—";
            formattedMac = PrivacyRedactor.RedactText(formattedMac, options.RedactSensitive);

            details.Add(new CheckDetail(nic.Name,
                $"{nic.NetworkInterfaceType} | {speed} | IPv4: {(v4.Count > 0 ? string.Join(", ", v4) : "—")} | MAC: {formattedMac}"));
        }

        if (context.PrimaryGateway is not null)
        {
            var gwDisplay = PrivacyRedactor.RedactIp(IPAddress.Parse(context.PrimaryGateway), options.RedactSensitive);
            details.Add(new CheckDetail(lang == DiagnosticLanguage.Tr ? "Varsayılan Ağ Geçidi" : "Default Gateway", gwDisplay));
        }
        if (context.SystemDnsServers.Count > 0)
        {
            var dnsDisplay = string.Join(", ", context.SystemDnsServers.Take(4)
                .Select(d => IPAddress.TryParse(d, out var ip) ? PrivacyRedactor.RedactIp(ip, options.RedactSensitive) : d));
            details.Add(new CheckDetail(lang == DiagnosticLanguage.Tr ? "Sistem DNS" : "System DNS", dnsDisplay));
        }

        context.HasActiveAdapter = activeAdapters.Count > 0;
        sw.Stop();

        var status = context.HasActiveAdapter ? CheckStatus.Pass : CheckStatus.Fail;
        string summary = context.HasActiveAdapter
            ? (lang == DiagnosticLanguage.Tr
                ? $"{activeAdapters.Count} etkin bağdaştırıcı bulundu"
                : $"{activeAdapters.Count} active network adapter(s) detected")
            : (lang == DiagnosticLanguage.Tr
                ? "Etkin ağ bağdaştırıcısı bulunamadı"
                : "No active network adapter found");

        return Task.FromResult(new CheckResult
        {
            Id = Id,
            Name = Strings.Get("check.adapter.name", lang),
            Status = status,
            Summary = summary,
            DurationMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
            Details = details,
            ProbableCause = status == CheckStatus.Fail
                ? (lang == DiagnosticLanguage.Tr ? "Wi-Fi kapalı, kablo takılı değil veya bağdaştırıcı devre dışı." : "Wi-Fi is disabled, Ethernet cable is unplugged, or adapter is disabled.")
                : null,
            SuggestedAction = status == CheckStatus.Fail
                ? (lang == DiagnosticLanguage.Tr ? "Ağ bağlantısını ve bağdaştırıcı durumunu kontrol edin." : "Verify physical cable/Wi-Fi and adapter status.")
                : null,
            Metrics = new Dictionary<string, object?> { ["activeAdapters"] = activeAdapters.Count, ["hasGateway"] = context.PrimaryGateway is not null }
        });
    }
}

public sealed class GatewayCheck : ICheck
{
    public string Id => "gateway";

    public async Task<CheckResult> RunAsync(DiagnosticOptions options, DiagnosticContext context, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var lang = options.Language;

        if (!context.HasActiveAdapter || string.IsNullOrEmpty(context.PrimaryGateway))
        {
            sw.Stop();
            return new CheckResult
            {
                Id = Id,
                Name = Strings.Get("check.gateway.name", lang),
                Status = context.HasActiveAdapter ? CheckStatus.Warn : CheckStatus.Skipped,
                Summary = lang == DiagnosticLanguage.Tr ? "Varsayılan IPv4 ağ geçidi bulunamadı" : "No default IPv4 gateway detected",
                DurationMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1)
            };
        }

        var gwIp = IPAddress.Parse(context.PrimaryGateway);
        var gwDisplay = PrivacyRedactor.RedactIp(gwIp, options.RedactSensitive);
        var rtts = new List<double>();

        using var ping = new Ping();
        for (int i = 0; i < 3; i++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var reply = await ping.SendPingAsync(gwIp, Math.Min(options.TimeoutMs, 1500));
                if (reply.Status == IPStatus.Success)
                    rtts.Add(reply.RoundtripTime);
            }
            catch { /* handled by rtts count */ }
        }

        sw.Stop();
        if (rtts.Count > 0)
        {
            double avg = Math.Round(rtts.Average(), 1);
            var status = avg > 30 ? CheckStatus.Warn : CheckStatus.Pass;
            return new CheckResult
            {
                Id = Id,
                Name = Strings.Get("check.gateway.name", lang),
                Status = status,
                Summary = lang == DiagnosticLanguage.Tr
                    ? $"Ağ geçidi ({gwDisplay}) yanıt veriyor — ort. {avg} ms ({rtts.Count}/3)"
                    : $"Gateway ({gwDisplay}) reachable — avg {avg} ms ({rtts.Count}/3)",
                DurationMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
                Details =
                [
                    new(lang == DiagnosticLanguage.Tr ? "Ağ Geçidi" : "Gateway", gwDisplay),
                    new(lang == DiagnosticLanguage.Tr ? "Yanıtlar" : "Replies", $"{rtts.Count}/3"),
                    new(lang == DiagnosticLanguage.Tr ? "Ortalama Gecikme" : "Average RTT", $"{avg} ms")
                ],
                ProbableCause = status == CheckStatus.Warn
                    ? (lang == DiagnosticLanguage.Tr ? "Yerel ağda yüksek gecikme (Wi-Fi paraziti veya yoğun yerel trafik)." : "Elevated local network latency (Wi-Fi interference or local congestion).")
                    : null,
                Metrics = new Dictionary<string, object?> { ["avgMs"] = avg, ["replies"] = rtts.Count }
            };
        }

        return new CheckResult
        {
            Id = Id,
            Name = Strings.Get("check.gateway.name", lang),
            Status = CheckStatus.Unknown,
            Summary = lang == DiagnosticLanguage.Tr
                ? $"Ağ geçidi ({gwDisplay}) ping'e yanıt vermedi; yerel ağ durumu doğrulanamadı"
                : $"Gateway ({gwDisplay}) did not reply to ping; local link status could not be verified",
            DurationMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
            Details = [new(lang == DiagnosticLanguage.Tr ? "Ağ Geçidi" : "Gateway", gwDisplay)],
            ProbableCause = lang == DiagnosticLanguage.Tr
                ? "Yönlendirici güvenlik politikası gereği ICMP'yi engelliyor olabilir veya yerel bağlantı kopuk olabilir."
                : "Router may block ICMP ping by policy, or the local network link may be down.",
            SuggestedAction = lang == DiagnosticLanguage.Tr
                ? "Dış internet kontrolleri başarılıysa yönlendiriciniz ICMP'yi engelliyordur (normal)."
                : "If external checks pass, your router simply blocks ICMP ping (normal).",
            Metrics = new Dictionary<string, object?> { ["replies"] = 0 }
        };
    }
}

/// <summary>GoodbyeDPI rewrites the start of connections, which some servers answer by breaking them off.</summary>
public static class PacketTool
{
    public static bool IsRunning()
    {
        var found = Process.GetProcessesByName("goodbyedpi");
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }

    public static string Explain(DiagnosticLanguage lang) => lang == DiagnosticLanguage.Tr
        ? "GoodbyeDPI çalışıyor ve bağlantıların başlangıcını değiştiriyor. Bazı sunucular bu yüzden bağlantıyı kesebilir. Emin olmak için onu durdurup testi tekrarla."
        : "GoodbyeDPI is running and changes the start of connections. Some servers may break them off because of that. To be sure, stop it and run the test again.";
}

public sealed class DnsCheck : ICheck
{
    /// <summary>A name that is not in any cache is asked from server to server; a few hundred milliseconds are normal for that.</summary>
    private const double SlowMs = 500;

    public string Id => "dns";

    public async Task<CheckResult> RunAsync(DiagnosticOptions options, DiagnosticContext context, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var lang = options.Language;
        var details = new List<CheckDetail>();
        bool sysOk = false;
        double sysMs = 0;

        try
        {
            var t0 = Stopwatch.StartNew();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(options.TimeoutMs);
            var addrs = await Dns.GetHostAddressesAsync(options.TargetHost, cts.Token);
            t0.Stop();
            sysMs = Math.Round(t0.Elapsed.TotalMilliseconds, 1);
            sysOk = addrs.Length > 0;
            details.Add(new CheckDetail(
                lang == DiagnosticLanguage.Tr ? "Sistem DNS" : "System DNS",
                $"{string.Join(", ", addrs.Take(3).Select(a => a.ToString()))} ({sysMs} ms)"));
        }
        catch (Exception ex)
        {
            details.Add(new CheckDetail(lang == DiagnosticLanguage.Tr ? "Sistem DNS" : "System DNS", $"FAIL: {ex.Message}"));
        }

        // Direct UDP checks to Cloudflare & Google
        int publicOk = 0;
        foreach (var (label, serverIp) in new[] { ("Cloudflare 1.1.1.1", "1.1.1.1"), ("Google 8.8.8.8", "8.8.8.8") })
        {
            try
            {
                var resp = await DnsWireCodec.QueryUdpAsync(IPAddress.Parse(serverIp), options.TargetHost, options.TimeoutMs, ct);
                if (resp.ResponseCode == 0 && resp.Addresses.Count > 0)
                {
                    publicOk++;
                    details.Add(new CheckDetail(label, $"{string.Join(", ", resp.Addresses.Take(2))} ({Math.Round(resp.ElapsedMs, 1)} ms)"));
                }
                else
                {
                    details.Add(new CheckDetail(label, $"RCODE={resp.ResponseCode} ({Math.Round(resp.ElapsedMs, 1)} ms)"));
                }
            }
            catch (Exception ex)
            {
                details.Add(new CheckDetail(label, $"FAIL: {ex.Message}"));
            }
        }

        sw.Stop();
        CheckStatus status;
        string summary;
        string? cause = null;
        string? action = null;

        if (sysOk && sysMs <= SlowMs)
        {
            status = CheckStatus.Pass;
            summary = lang == DiagnosticLanguage.Tr
                ? $"{options.TargetHost} sistem DNS ile {sysMs} ms içinde çözümlendi"
                : $"Resolved {options.TargetHost} via system DNS in {sysMs} ms";
        }
        else if (sysOk)
        {
            status = CheckStatus.Warn;
            summary = lang == DiagnosticLanguage.Tr
                ? $"{options.TargetHost} çözümlendi ancak yavaş ({sysMs} ms)"
                : $"Resolved {options.TargetHost}, but lookup was slow ({sysMs} ms)";
            cause = PacketTool.IsRunning()
                ? (lang == DiagnosticLanguage.Tr ? "GoodbyeDPI çalışıyor. Ayarına göre DNS sorularını başka bir sunucuya yönlendirebilir; o zaman Windows'taki DNS ayarını değiştirmek sonucu değiştirmez." : "GoodbyeDPI is running. Depending on its settings it sends DNS queries to another server; changing the DNS setting in Windows then makes no difference.")
                : (lang == DiagnosticLanguage.Tr ? "Yapılandırılmış DNS sunucusu yavaş yanıt veriyor." : "Configured DNS server is responding slowly.");
        }
        else if (publicOk > 0)
        {
            status = CheckStatus.Fail;
            summary = lang == DiagnosticLanguage.Tr
                ? "Sistem DNS başarısız oldu, ancak genel DNS (1.1.1.1/8.8.8.8) çalışıyor"
                : "System DNS failed, while public DNS (1.1.1.1/8.8.8.8) succeeded";
            cause = lang == DiagnosticLanguage.Tr ? "Yapılandırılmış yerel/ISS DNS sunucusu yanıt vermiyor." : "Configured local/system DNS resolver is failing.";
            action = lang == DiagnosticLanguage.Tr ? "DNS önbelleğini temizleyin veya geçici olarak 1.1.1.1 / 8.8.8.8 deneyin." : "Flush DNS cache or temporarily test with 1.1.1.1 / 8.8.8.8.";
        }
        else
        {
            status = CheckStatus.Fail;
            summary = lang == DiagnosticLanguage.Tr
                ? $"{options.TargetHost} ne sistem ne de genel DNS ile çözümlenemedi"
                : $"Failed to resolve {options.TargetHost} via both system and public DNS";
            cause = lang == DiagnosticLanguage.Tr ? "İnternet erişimi yok veya UDP 53 portu engelleniyor." : "No internet connectivity or UDP port 53 is blocked.";
            action = lang == DiagnosticLanguage.Tr ? "Güvenlik duvarı/VPN kurallarını ve ağ bağlantısını kontrol edin." : "Check firewall/VPN rules and network connectivity.";
        }

        return new CheckResult
        {
            Id = Id,
            Name = Strings.Get("check.dns.name", lang),
            Status = status,
            Summary = summary,
            DurationMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
            Details = details,
            ProbableCause = cause,
            SuggestedAction = action,
            Metrics = new Dictionary<string, object?> { ["systemDnsOk"] = sysOk, ["systemDnsMs"] = sysMs, ["publicDnsOk"] = publicOk }
        };
    }
}

public sealed class PingCheck : ICheck
{
    public string Id => "ping";

    public async Task<CheckResult> RunAsync(DiagnosticOptions options, DiagnosticContext context, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var lang = options.Language;
        var targets = new[] { "1.1.1.1", "8.8.8.8", options.TargetHost }.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var details = new List<CheckDetail>();
        int totalSent = 0, totalReceived = 0;
        var allRtts = new List<double>();
        int targetsReached = 0;

        using var ping = new Ping();
        foreach (var target in targets)
        {
            var rtts = new List<double>();
            for (int i = 0; i < options.PingCount; i++)
            {
                ct.ThrowIfCancellationRequested();
                totalSent++;
                try
                {
                    var reply = await ping.SendPingAsync(target, options.TimeoutMs);
                    if (reply.Status == IPStatus.Success)
                    {
                        rtts.Add(reply.RoundtripTime);
                        allRtts.Add(reply.RoundtripTime);
                        totalReceived++;
                    }
                }
                catch { /* counted as lost */ }
            }

            if (rtts.Count > 0)
            {
                targetsReached++;
                double avg = Math.Round(rtts.Average(), 1);
                double loss = Math.Round((1.0 - (double)rtts.Count / options.PingCount) * 100, 1);
                double jitter = ComputeJitter(rtts);
                details.Add(new CheckDetail(target, $"min {rtts.Min()} / avg {avg} / max {rtts.Max()} ms | jitter {jitter} ms | loss {loss}%"));
            }
            else
            {
                details.Add(new CheckDetail(target, lang == DiagnosticLanguage.Tr ? "Yanıt yok (%100 kayıp)" : "No reply (100% loss)"));
            }
        }

        sw.Stop();
        double overallLoss = totalSent > 0 ? Math.Round((1.0 - (double)totalReceived / totalSent) * 100, 1) : 100;
        double overallAvg = allRtts.Count > 0 ? Math.Round(allRtts.Average(), 1) : 0;
        double overallJitter = ComputeJitter(allRtts);

        CheckStatus status;
        string summary;
        string? cause = null;

        if (targetsReached == 0)
        {
            status = CheckStatus.Fail;
            summary = lang == DiagnosticLanguage.Tr ? "Hiçbir dış ICMP hedefine ulaşılamadı (%100 kayıp)" : "All external ICMP targets unreachable (100% loss)";
            cause = lang == DiagnosticLanguage.Tr ? "İnternet erişimi yok veya ICMP trafiği engellenmiş." : "No internet connectivity or outbound ICMP is blocked.";
        }
        else if (overallLoss > 5 || overallAvg > 120)
        {
            status = CheckStatus.Warn;
            summary = lang == DiagnosticLanguage.Tr
                ? $"Bağlantı var ancak yüksek gecikme/kayıp: ort. {overallAvg} ms, kayıp %{overallLoss}"
                : $"Reachable with elevated latency/loss: avg {overallAvg} ms, loss {overallLoss}%";
            cause = lang == DiagnosticLanguage.Tr ? "Ağ yoğunluğu, zayıf Wi-Fi sinyali veya dalgalı yönlendirme." : "Network congestion, weak Wi-Fi signal, or unstable routing.";
        }
        else
        {
            status = CheckStatus.Pass;
            summary = lang == DiagnosticLanguage.Tr
                ? $"{targetsReached}/{targets.Length} hedef erişilebilir — ort. {overallAvg} ms, jitter {overallJitter} ms, kayıp %{overallLoss}"
                : $"{targetsReached}/{targets.Length} targets reachable — avg {overallAvg} ms, jitter {overallJitter} ms, loss {overallLoss}%";
        }

        return new CheckResult
        {
            Id = Id,
            Name = Strings.Get("check.ping.name", lang),
            Status = status,
            Summary = summary,
            DurationMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
            Details = details,
            ProbableCause = cause,
            Metrics = new Dictionary<string, object?>
            {
                ["avgMs"] = overallAvg,
                ["jitterMs"] = overallJitter,
                ["lossPct"] = overallLoss,
                ["targetsReached"] = targetsReached
            }
        };
    }

    public static double ComputeJitter(IReadOnlyList<double> rtts)
    {
        if (rtts.Count < 2) return 0;
        double sum = 0;
        for (int i = 1; i < rtts.Count; i++)
            sum += Math.Abs(rtts[i] - rtts[i - 1]);
        return Math.Round(sum / (rtts.Count - 1), 1);
    }
}

public sealed class TracerouteCheck : ICheck
{
    public string Id => "traceroute";

    public async Task<CheckResult> RunAsync(DiagnosticOptions options, DiagnosticContext context, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var lang = options.Language;

        if (options.QuickMode)
        {
            sw.Stop();
            return new CheckResult
            {
                Id = Id,
                Name = Strings.Get("check.traceroute.name", lang),
                Status = CheckStatus.Skipped,
                Summary = lang == DiagnosticLanguage.Tr ? "Hızlı modda atlandı (--quick)" : "Skipped in quick mode (--quick)",
                DurationMs = 0
            };
        }

        bool tr = lang == DiagnosticLanguage.Tr;
        IPAddress target;
        try { target = (await Dns.GetHostAddressesAsync(options.TargetHost, ct))[0]; } // one address for the whole way, a name can lead to several
        catch (SocketException e)
        {
            return new CheckResult { Id = Id, Name = Strings.Get("check.traceroute.name", lang), Status = CheckStatus.Fail, Summary = tr ? "Hedefin adresi bulunamadı" : "The address of the target was not found", DurationMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1), Details = [new(tr ? "Hata" : "Error", e.Message)] };
        }

        // All distances at once: one after the other, silent routers alone would take over half a minute.
        var hops = await Task.WhenAll(Enumerable.Range(1, options.MaxHops).Select(ttl => ProbeAsync(target, ttl, ct)));
        ct.ThrowIfCancellationRequested();
        sw.Stop();
        var (status, summary, shown) = Judge(hops, options.TargetHost, lang);

        return new CheckResult
        {
            Id = Id,
            Name = Strings.Get("check.traceroute.name", lang),
            Status = status,
            Summary = summary,
            DurationMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
            Details = [.. hops.Take(shown).Select((h, n) => new CheckDetail($"{(tr ? "Durak" : "Hop")} {n + 1}", h.Address is null
                ? (tr ? "yanıt vermiyor" : "does not answer")
                : $"{(n == 0 ? PrivacyRedactor.RedactOwnIp(h.Address, options.RedactSensitive) : PrivacyRedactor.RedactIp(h.Address, options.RedactSensitive))}, {(h.Ms < 1 ? (tr ? "1 ms'den az" : "under 1 ms") : $"{Math.Round(h.Ms)} ms")}"))],
            Metrics = new Dictionary<string, object?> { ["hops"] = shown, ["reached"] = hops.Any(h => h.IsTarget) }
        };
    }

    public readonly record struct Hop(IPAddress? Address, double Ms, bool IsTarget);

    /// <summary>Routers may stay silent and still pass everything on, so silence alone is never a warning.</summary>
    public static (CheckStatus Status, string Summary, int Shown) Judge(IReadOnlyList<Hop> hops, string host, DiagnosticLanguage lang)
    {
        bool tr = lang == DiagnosticLanguage.Tr;
        for (int i = 0; i < hops.Count; i++)
            if (hops[i].IsTarget) return (CheckStatus.Pass, tr ? $"{host} hedefine {i + 1} durakta ulaşıldı" : $"Reached {host} in {i + 1} hops", i + 1);
        int last = hops.Count;
        while (last > 0 && hops[last - 1].Address is null) last--;
        return last == 0
            ? (CheckStatus.Fail, tr ? "Hiçbir durak yanıt vermedi" : "No hop answered", 0)
            : (CheckStatus.Unknown, tr ? $"{last} durak izlendi, sonrası yanıt vermiyor. Tek başına sorun değildir." : $"Followed {last} hops, the rest does not answer. That alone is not a problem.", last);
    }

    private static async Task<Hop> ProbeAsync(IPAddress target, int ttl, CancellationToken ct)
    {
        IPAddress? address = null;
        double best = double.MaxValue;
        bool isTarget = false;
        for (int attempt = 0; attempt < 2 && !ct.IsCancellationRequested; attempt++)
        {
            try
            {
                using var ping = new Ping();
                var clock = Stopwatch.StartNew(); // Windows reports no time for routers on the way
                var reply = await ping.SendPingAsync(target, 1500, new byte[32], new PingOptions(ttl, true));
                double ms = clock.Elapsed.TotalMilliseconds;
                if (reply.Status is not (IPStatus.TtlExpired or IPStatus.TimeExceeded or IPStatus.Success)) continue;
                if (ms < best) (address, best) = (reply.Address, ms);
                isTarget |= reply.Status == IPStatus.Success;
            }
            catch (PingException) { }
        }
        return new(address, best, isTarget);
    }
}

public sealed class MtuCheck : ICheck
{
    public string Id => "mtu";

    public async Task<CheckResult> RunAsync(DiagnosticOptions options, DiagnosticContext context, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var lang = options.Language;

        if (options.QuickMode)
        {
            sw.Stop();
            return new CheckResult
            {
                Id = Id,
                Name = Strings.Get("check.mtu.name", lang),
                Status = CheckStatus.Skipped,
                Summary = lang == DiagnosticLanguage.Tr ? "Hızlı modda atlandı (--quick)" : "Skipped in quick mode (--quick)",
                DurationMs = 0
            };
        }

        int low = 576 - 28;   // 548 payload
        int high = 1500 - 28; // 1472 payload
        int bestPayload = -1;

        using var ping = new Ping();
        // First verify smallest payload works
        try
        {
            var probe = await ping.SendPingAsync("1.1.1.1", 1500, new byte[low], new PingOptions(64, true));
            if (probe.Status == IPStatus.Success)
            {
                bestPayload = low;
                int lo = low + 1, hi = high;
                while (lo <= hi)
                {
                    ct.ThrowIfCancellationRequested();
                    int mid = (lo + hi) / 2;
                    var reply = await ping.SendPingAsync("1.1.1.1", 1200, new byte[mid], new PingOptions(64, true));
                    if (reply.Status == IPStatus.Success)
                    {
                        bestPayload = mid;
                        lo = mid + 1;
                    }
                    else
                    {
                        hi = mid - 1;
                    }
                }
            }
        }
        catch { /* handled below */ }

        sw.Stop();
        if (bestPayload < 0)
        {
            return new CheckResult
            {
                Id = Id,
                Name = Strings.Get("check.mtu.name", lang),
                Status = CheckStatus.Unknown,
                Summary = lang == DiagnosticLanguage.Tr ? "Path MTU belirlenemedi (ICMP DF testi yanıt vermedi)" : "Path MTU could not be determined (ICMP DF probes did not reply)",
                DurationMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1)
            };
        }

        int mtu = bestPayload + 28; // IPv4 (20) + ICMP (8)
        var status = mtu >= 1450 ? CheckStatus.Pass : CheckStatus.Warn;
        string summary = lang == DiagnosticLanguage.Tr
            ? $"Keşfedilen Path MTU: {mtu} bayt (en büyük ICMP yükü: {bestPayload} bayt)"
            : $"Discovered Path MTU: {mtu} bytes (max ICMP payload: {bestPayload} bytes)";

        return new CheckResult
        {
            Id = Id,
            Name = Strings.Get("check.mtu.name", lang),
            Status = status,
            Summary = summary,
            DurationMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
            Details =
            [
                new("Path MTU", $"{mtu} bytes"),
                new(lang == DiagnosticLanguage.Tr ? "Maks. ICMP Yükü" : "Max ICMP Payload", $"{bestPayload} bytes"),
                new(lang == DiagnosticLanguage.Tr ? "Standart Ethernet" : "Standard Ethernet", "1500 bytes (PPPoE: 1492)")
            ],
            ProbableCause = status == CheckStatus.Warn
                ? (lang == DiagnosticLanguage.Tr ? "VPN tüneli veya PPPoE nedeniyle MTU standart değerin altında." : "MTU is below standard due to VPN tunnel or PPPoE encapsulation.")
                : null,
            Metrics = new Dictionary<string, object?> { ["mtu"] = mtu, ["payload"] = bestPayload }
        };
    }
}

public sealed class TcpPortCheck : ICheck
{
    public string Id => "tcp";

    public async Task<CheckResult> RunAsync(DiagnosticOptions options, DiagnosticContext context, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var lang = options.Language;
        try
        {
            using var tcp = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(options.TimeoutMs);
            await tcp.ConnectAsync(options.TargetHost, options.TcpPort, cts.Token);
            sw.Stop();

            string remote = tcp.Client.RemoteEndPoint?.ToString() ?? $"{options.TargetHost}:{options.TcpPort}";
            return new CheckResult
            {
                Id = Id,
                Name = Strings.Get("check.tcp.name", lang),
                Status = CheckStatus.Pass,
                Summary = lang == DiagnosticLanguage.Tr
                    ? $"{options.TargetHost}:{options.TcpPort} bağlantısı {Math.Round(sw.Elapsed.TotalMilliseconds, 1)} ms içinde kuruldu"
                    : $"Connected to {options.TargetHost}:{options.TcpPort} in {Math.Round(sw.Elapsed.TotalMilliseconds, 1)} ms",
                DurationMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
                Details =
                [
                    new(lang == DiagnosticLanguage.Tr ? "Uzak Uç Nokta" : "Remote Endpoint", remote),
                    new(lang == DiagnosticLanguage.Tr ? "Bağlantı Süresi" : "Connect Time", $"{Math.Round(sw.Elapsed.TotalMilliseconds, 1)} ms")
                ],
                Metrics = new Dictionary<string, object?> { ["connected"] = true, ["connectMs"] = Math.Round(sw.Elapsed.TotalMilliseconds, 1) }
            };
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new CheckResult
            {
                Id = Id,
                Name = Strings.Get("check.tcp.name", lang),
                Status = CheckStatus.Fail,
                Summary = lang == DiagnosticLanguage.Tr
                    ? $"{options.TargetHost}:{options.TcpPort} TCP bağlantısı başarısız"
                    : $"TCP connection to {options.TargetHost}:{options.TcpPort} failed",
                DurationMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
                Details = [new(lang == DiagnosticLanguage.Tr ? "Hata" : "Error", ex.Message)],
                ProbableCause = lang == DiagnosticLanguage.Tr ? "Hedef port kapalı, güvenlik duvarı engelliyor veya rota yok." : "Target port is closed, blocked by firewall, or host unreachable.",
                Metrics = new Dictionary<string, object?> { ["connected"] = false }
            };
        }
    }
}

public sealed class HttpTlsCheck : ICheck
{
    public string Id => "http";

    public async Task<CheckResult> RunAsync(DiagnosticOptions options, DiagnosticContext context, CancellationToken ct)
    {
        var first = await TryAsync(options, ipv4Only: false, ct);
        // A wrong certificate stays wrong. A connection that breaks off gets a second try over IPv4, as browsers do.
        if (first.Status != CheckStatus.Fail || !Equals(first.Metrics["sslErrors"], nameof(SslPolicyErrors.None)) || ct.IsCancellationRequested) return first;
        return Combine(first, await TryAsync(options, ipv4Only: true, ct), options.Language, PacketTool.IsRunning());
    }

    /// <summary>What two tries say together: a site that opens over IPv4 is not down.</summary>
    public static CheckResult Combine(CheckResult first, CheckResult second, DiagnosticLanguage lang, bool packetTool)
    {
        bool tr = lang == DiagnosticLanguage.Tr;
        string? tool = packetTool ? PacketTool.Explain(lang) : null;
        if (second.Status == CheckStatus.Fail) return first with { ProbableCause = tool ?? first.ProbableCause };
        return second with
        {
            Status = CheckStatus.Warn,
            Summary = tr ? "İlk bağlantı kesildi, IPv4 üzerinden ikinci deneme çalıştı" : "The first connection broke off, a second try over IPv4 worked",
            DurationMs = first.DurationMs + second.DurationMs,
            Details = [.. second.Details, new(tr ? "İlk deneme" : "First try", first.Details[^1].Value)],
            ProbableCause = tool ?? (tr ? "Site açılıyor ama bağlantı bazen kesiliyor. IPv6 yolu ya da bağlantıya karışan bir program neden olabilir." : "The site opens, but connections sometimes break off. The IPv6 route or a program that changes connections may cause this."),
        };
    }

    private async Task<CheckResult> TryAsync(DiagnosticOptions options, bool ipv4Only, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var lang = options.Language;
        string? certSubject = null, certIssuer = null, tlsProtocol = null;
        int? daysUntilExpiry = null;
        SslPolicyErrors sslErrors = SslPolicyErrors.None;

        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromMilliseconds(options.TimeoutMs),
            SslOptions = new SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (_, cert, _, errors) =>
                {
                    sslErrors = errors;
                    if (cert is not null)
                    {
                        using var x509 = new X509Certificate2(cert);
                        certSubject = x509.Subject;
                        certIssuer = x509.Issuer;
                        daysUntilExpiry = (int)(x509.NotAfter.ToUniversalTime() - DateTime.UtcNow).TotalDays;
                    }
                    return errors == SslPolicyErrors.None;
                }
            }
        };

        if (ipv4Only)
            handler.ConnectCallback = async (c, token) =>
            {
                var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(await Dns.GetHostAddressesAsync(c.DnsEndPoint.Host, AddressFamily.InterNetwork, token), c.DnsEndPoint.Port, token);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch { socket.Dispose(); throw; }
            };

        try
        {
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromMilliseconds(options.TimeoutMs + 1500) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("NetCheck/1.0");
            string url = $"https://{options.TargetHost}/";
            using var response = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, url), ct);
            sw.Stop();

            tlsProtocol = response.Version.ToString();
            var details = new List<CheckDetail>
            {
                new("URL", url),
                new("HTTP", $"{(int)response.StatusCode} {response.ReasonPhrase} (HTTP/{tlsProtocol})"),
                new(lang == DiagnosticLanguage.Tr ? "Yanıt Süresi" : "Response Time", $"{Math.Round(sw.Elapsed.TotalMilliseconds, 1)} ms")
            };
            if (certIssuer is not null) details.Add(new(lang == DiagnosticLanguage.Tr ? "Sertifika Sağlayıcı" : "Cert Issuer", certIssuer));
            if (daysUntilExpiry.HasValue) details.Add(new(lang == DiagnosticLanguage.Tr ? "Sertifika Kalan Gün" : "Cert Days Remaining", $"{daysUntilExpiry.Value} d"));

            var status = CheckStatus.Pass;
            string? cause = null;
            if (daysUntilExpiry is < 14)
            {
                status = CheckStatus.Warn;
                cause = lang == DiagnosticLanguage.Tr ? "TLS sertifikasının süresi yakında doluyor." : "TLS certificate is expiring soon.";
            }
            else if ((int)response.StatusCode >= 500)
            {
                status = CheckStatus.Warn;
                cause = lang == DiagnosticLanguage.Tr ? "Uzak sunucu 5xx sunucu hatası döndürdü." : "Remote server returned a 5xx server error.";
            }

            return new CheckResult
            {
                Id = Id,
                Name = Strings.Get("check.http.name", lang),
                Status = status,
                Summary = lang == DiagnosticLanguage.Tr
                    ? $"HTTPS {(int)response.StatusCode} — {Math.Round(sw.Elapsed.TotalMilliseconds, 1)} ms (TLS geçerli, {daysUntilExpiry?.ToString() ?? "?"} gün)"
                    : $"HTTPS {(int)response.StatusCode} — {Math.Round(sw.Elapsed.TotalMilliseconds, 1)} ms (TLS valid, {daysUntilExpiry?.ToString() ?? "?"}d left)",
                DurationMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
                Details = details,
                ProbableCause = cause,
                Metrics = new Dictionary<string, object?> { ["statusCode"] = (int)response.StatusCode, ["certDays"] = daysUntilExpiry }
            };
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new CheckResult
            {
                Id = Id,
                Name = Strings.Get("check.http.name", lang),
                Status = CheckStatus.Fail,
                Summary = lang == DiagnosticLanguage.Tr ? $"HTTPS/TLS isteği başarısız oldu ({options.TargetHost})" : $"HTTPS/TLS request failed ({options.TargetHost})",
                DurationMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
                Details =
                [
                    new("URL", $"https://{options.TargetHost}/"),
                    new("SSL Errors", sslErrors.ToString()),
                    new(lang == DiagnosticLanguage.Tr ? "Hata" : "Error", ex.InnerException?.Message ?? ex.Message)
                ],
                ProbableCause = sslErrors != SslPolicyErrors.None
                    ? (lang == DiagnosticLanguage.Tr ? "TLS sertifikası geçersiz, süresi dolmuş veya bir proxy sertifikayı değiştiriyor." : "TLS certificate is invalid, expired, or intercepted by a proxy.")
                    : (lang == DiagnosticLanguage.Tr ? "Hedef sunucuya HTTPS bağlantısı kurulamadı." : "Could not complete HTTPS handshake with target."),
                Metrics = new Dictionary<string, object?> { ["sslErrors"] = sslErrors.ToString() }
            };
        }
    }
}

public sealed class Ipv6Check : ICheck
{
    public string Id => "ipv6";

    public async Task<CheckResult> RunAsync(DiagnosticOptions options, DiagnosticContext context, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var lang = options.Language;

        if (!context.HasIpv6Address)
        {
            sw.Stop();
            return new CheckResult
            {
                Id = Id,
                Name = Strings.Get("check.ipv6.name", lang),
                Status = CheckStatus.Warn,
                Summary = lang == DiagnosticLanguage.Tr ? "Genel IPv6 adresi yapılandırılmamış (yalnızca IPv4)" : "No global IPv6 address configured (IPv4-only network)",
                DurationMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
                Details = [new("IPv6", lang == DiagnosticLanguage.Tr ? "Devre dışı veya ISS tarafından atanmamış" : "Disabled or not assigned by network")]
            };
        }

        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(IPAddress.Parse("2606:4700:4700::1111"), options.TimeoutMs);
            sw.Stop();
            if (reply.Status == IPStatus.Success)
            {
                return new CheckResult
                {
                    Id = Id,
                    Name = Strings.Get("check.ipv6.name", lang),
                    Status = CheckStatus.Pass,
                    Summary = lang == DiagnosticLanguage.Tr
                        ? $"IPv6 bağlantısı aktif (2606:4700:4700::1111 — {reply.RoundtripTime} ms)"
                        : $"IPv6 connectivity active (2606:4700:4700::1111 — {reply.RoundtripTime} ms)",
                    DurationMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
                    Details = [new("Target", "2606:4700:4700::1111"), new("RTT", $"{reply.RoundtripTime} ms")]
                };
            }
        }
        catch { /* falls through to warn */ }

        sw.Stop();
        return new CheckResult
        {
            Id = Id,
            Name = Strings.Get("check.ipv6.name", lang),
            Status = CheckStatus.Warn,
            Summary = lang == DiagnosticLanguage.Tr ? "Yerel IPv6 adresi var ancak dış IPv6 erişimi yanıt vermedi" : "Local IPv6 address present, but external IPv6 target did not reply",
            DurationMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1)
        };
    }
}

public sealed class ProxyCheck : ICheck
{
    public string Id => "proxy";

    /// <summary>Scheme, host and port only: proxy addresses may carry a user name and password.</summary>
    public static string DisplayAddress(string value, bool redact)
    {
        value = value.Trim();
        int schemeEnd = value.IndexOf("://", StringComparison.Ordinal);
        string scheme = schemeEnd < 0 ? "" : value[..(schemeEnd + 3)];
        // Cut at the last '@' first, so a password containing '/', '?' or '@' cannot leak.
        string rest = value[scheme.Length..];
        rest = rest[(rest.LastIndexOf('@') + 1)..];
        int end = rest.IndexOfAny(['/', '?', '#']);
        return PrivacyRedactor.RedactText(scheme + (end < 0 ? rest : rest[..end]), redact);
    }

    public Task<CheckResult> RunAsync(DiagnosticOptions options, DiagnosticContext context, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var lang = options.Language;
        var details = new List<CheckDetail>();

        var probeUri = new Uri($"https://{options.TargetHost}/");
        var proxy = HttpClient.DefaultProxy;
        Uri? proxyUri = null;
        bool bypassed = true;

        if (proxy is not null)
        {
            bypassed = proxy.IsBypassed(probeUri);
            if (!bypassed)
                proxyUri = proxy.GetProxy(probeUri);
        }

        string? envHttp = Environment.GetEnvironmentVariable("HTTP_PROXY") ?? Environment.GetEnvironmentVariable("http_proxy");
        string? envHttps = Environment.GetEnvironmentVariable("HTTPS_PROXY") ?? Environment.GetEnvironmentVariable("https_proxy");

        bool hasProxy = (proxyUri is not null && proxyUri != probeUri) || !string.IsNullOrWhiteSpace(envHttp) || !string.IsNullOrWhiteSpace(envHttps);

        if (proxyUri is not null && proxyUri != probeUri)
            details.Add(new CheckDetail(lang == DiagnosticLanguage.Tr ? "Sistem Proxy" : "System Proxy", DisplayAddress(proxyUri.ToString(), options.RedactSensitive)));
        if (!string.IsNullOrWhiteSpace(envHttp))
            details.Add(new CheckDetail("HTTP_PROXY", DisplayAddress(envHttp, options.RedactSensitive)));
        if (!string.IsNullOrWhiteSpace(envHttps))
            details.Add(new CheckDetail("HTTPS_PROXY", DisplayAddress(envHttps, options.RedactSensitive)));

        if (!hasProxy)
        {
            details.Add(new CheckDetail("Proxy", lang == DiagnosticLanguage.Tr ? "Doğrudan bağlantı (proxy yok)" : "Direct connection (no proxy detected)"));
        }

        sw.Stop();
        return Task.FromResult(new CheckResult
        {
            Id = Id,
            Name = Strings.Get("check.proxy.name", lang),
            Status = hasProxy ? CheckStatus.Warn : CheckStatus.Pass,
            Summary = hasProxy
                ? (lang == DiagnosticLanguage.Tr ? "Sistem veya ortam proxy yapılandırması etkin" : "System or environment proxy configuration is active")
                : (lang == DiagnosticLanguage.Tr ? "Proxy algılanmadı (doğrudan bağlantı)" : "No proxy detected (direct connection)"),
            DurationMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
            Details = details,
            ProbableCause = hasProxy
                ? (lang == DiagnosticLanguage.Tr ? "Aktif bir proxy, bazı bağlantıların engellenmesine veya yavaşlamasına neden olabilir." : "An active proxy can block, intercept, or slow down certain connections.")
                : null,
            Metrics = new Dictionary<string, object?> { ["proxyActive"] = hasProxy }
        });
    }
}
