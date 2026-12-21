using NetCheck.Core.Models;

namespace NetCheck.Core.Localization;

public static class Strings
{
    private static readonly Dictionary<string, (string En, string Tr)> Table = new(StringComparer.Ordinal)
    {
        ["app.title"] = ("Mihenk network test", "Mihenk ağ testi"),
        ["app.tagline"] = ("Step-by-step network & connectivity analyzer", "Adım adım ağ ve bağlantı analiz aracı"),
        ["status.pass"] = ("PASS", "BAŞARILI"),
        ["status.warn"] = ("WARN", "UYARI"),
        ["status.fail"] = ("FAIL", "BAŞARISIZ"),
        ["status.skipped"] = ("SKIP", "ATLANDI"),
        ["status.unknown"] = ("UNKNOWN", "BİLİNMİYOR"),

        ["check.adapter.name"] = ("Network Adapters & IP", "Ağ Bağdaştırıcıları ve IP"),
        ["check.gateway.name"] = ("Default Gateway", "Varsayılan Ağ Geçidi"),
        ["check.dns.name"] = ("DNS Resolution", "DNS Çözümleme"),
        ["check.ping.name"] = ("ICMP Connectivity & Latency", "ICMP Bağlantı ve Gecikme"),
        ["check.traceroute.name"] = ("Route Trace (Traceroute)", "Yol İzleme (Traceroute)"),
        ["check.mtu.name"] = ("Path MTU Discovery", "Yol MTU Keşfi"),
        ["check.tcp.name"] = ("TCP Port Reachability", "TCP Port Erişimi"),
        ["check.http.name"] = ("HTTPS & TLS Certificate", "HTTPS ve TLS Sertifikası"),
        ["check.ipv6.name"] = ("IPv6 Connectivity", "IPv6 Bağlantısı"),
        ["check.proxy.name"] = ("System Proxy Detection", "Sistem Proxy Algılama"),

        ["verdict.healthy.headline"] = ("Connection is healthy", "Bağlantı sağlıklı"),
        ["verdict.healthy.explanation"] = (
            "All core connectivity layers (local network, DNS, ICMP, TCP, and HTTPS/TLS) responded normally.",
            "Tüm temel bağlantı katmanları (yerel ağ, DNS, ICMP, TCP ve HTTPS/TLS) normal yanıt verdi."),
        ["verdict.healthy.step1"] = (
            "No action required. If a specific app still fails, check its own settings or service status.",
            "İşlem gerekmiyor. Belirli bir uygulama hâlâ çalışmıyorsa uygulamanın kendi ayarlarını veya servis durumunu kontrol edin."),

        ["verdict.degraded.headline"] = ("Connection works with warnings", "Bağlantı çalışıyor ancak uyarılar var"),
        ["verdict.degraded.explanation"] = (
            "Internet access is available, but elevated latency, packet loss, certificate warnings, or optional layer issues were observed.",
            "İnternet erişimi mevcut ancak yüksek gecikme, paket kaybı, sertifika uyarısı veya ikincil katman sorunları gözlendi."),
        ["verdict.degraded.step1"] = (
            "Review the highlighted WARN items below for specific latency, MTU, IPv6, or proxy details.",
            "Gecikme, MTU, IPv6 veya proxy ayrıntıları için aşağıdaki UYARI maddelerini inceleyin."),
        ["verdict.degraded.step2"] = (
            "If on Wi-Fi, compare with a wired Ethernet connection to rule out wireless interference.",
            "Wi-Fi kullanıyorsanız kablosuz paraziti elemek için kablolu Ethernet bağlantısıyla karşılaştırın."),

        ["verdict.no_adapter.headline"] = ("No active network adapter", "Etkin ağ bağdaştırıcısı yok"),
        ["verdict.no_adapter.explanation"] = (
            "No operational Ethernet or Wi-Fi adapter with an IP address was detected on this device.",
            "Bu cihazda IP adresine sahip çalışan bir Ethernet veya Wi-Fi bağdaştırıcısı algılanmadı."),
        ["verdict.no_adapter.step1"] = (
            "Check that Wi-Fi is enabled, Airplane Mode is off, or the Ethernet cable is firmly plugged in.",
            "Wi-Fi'ın açık olduğundan, Uçak Modu'nun kapalı olduğundan veya Ethernet kablosunun sıkıca takılı olduğundan emin olun."),
        ["verdict.no_adapter.step2"] = (
            "Verify the network adapter is enabled in Windows Network Connections (ncpa.cpl).",
            "Windows Ağ Bağlantıları (ncpa.cpl) içinde ağ bağdaştırıcısının etkin olduğunu doğrulayın."),

        ["verdict.local_down.headline"] = ("Local network gateway unreachable", "Yerel ağ geçidine ulaşılamıyor"),
        ["verdict.local_down.explanation"] = (
            "Neither the default gateway nor external internet targets responded. The issue appears to be between this device and the router/modem.",
            "Ne varsayılan ağ geçidi ne de dış internet hedefleri yanıt verdi. Sorun bu cihaz ile yönlendirici/modem arasında görünüyor."),
        ["verdict.local_down.step1"] = (
            "Check router/modem power and status lights, and verify cables or Wi-Fi association.",
            "Yönlendirici/modem güç ve durum ışıklarını, kabloları veya Wi-Fi bağlantısını kontrol edin."),
        ["verdict.local_down.step2"] = (
            "Try renewing your IP lease (ipconfig /release && ipconfig /renew) or restarting the router.",
            "IP kirasını yenilemeyi (ipconfig /release && ipconfig /renew) veya yönlendiriciyi yeniden başlatmayı deneyin."),

        ["verdict.dns_broken.headline"] = ("DNS resolution failed while IP connectivity works", "IP bağlantısı çalışıyor ancak DNS çözümleme başarısız"),
        ["verdict.dns_broken.explanation"] = (
            "Direct IP targets responded to ping, but domain names could not be resolved by the configured DNS server.",
            "Doğrudan IP hedefleri ping'e yanıt verdi ancak alan adları yapılandırılmış DNS sunucusu tarafından çözülemedi."),
        ["verdict.dns_broken.step1"] = (
            "Flush the local DNS cache (ipconfig /flushdns).",
            "Yerel DNS önbelleğini temizleyin (ipconfig /flushdns)."),
        ["verdict.dns_broken.step2"] = (
            "Test switching DNS temporarily to a public resolver (e.g., 1.1.1.1 or 8.8.8.8) in adapter settings.",
            "Bağdaştırıcı ayarlarında DNS'i geçici olarak genel bir çözümleyiciye (ör. 1.1.1.1 veya 8.8.8.8) geçirip test edin."),

        ["verdict.internet_down.headline"] = ("No internet reachability beyond local network", "Yerel ağ dışında internet erişimi yok"),
        ["verdict.internet_down.explanation"] = (
            "The local adapter is active (and gateway check did not show a local link outage), but all external internet checks failed.",
            "Yerel bağdaştırıcı etkin ancak tüm dış internet kontrolleri başarısız oldu."),
        ["verdict.internet_down.step1"] = (
            "Check if a VPN, firewall, or corporate proxy is blocking outbound traffic.",
            "Bir VPN, güvenlik duvarı veya kurumsal proxy'nin giden trafiği engelleyip engellemediğini kontrol edin."),
        ["verdict.internet_down.step2"] = (
            "Check modem WAN status or test from another device on the same network.",
            "Modem WAN durumunu kontrol edin veya aynı ağdaki başka bir cihazdan test edin."),

        ["verdict.target_blocked.headline"] = ("Internet is reachable, but target service failed", "İnternet erişilebilir ancak hedef servis başarısız"),
        ["verdict.target_blocked.explanation"] = (
            "General internet connectivity and DNS succeeded, but TCP or HTTPS to the requested target failed.",
            "Genel internet bağlantısı ve DNS başarılı oldu ancak istenen hedefe TCP veya HTTPS erişimi başarısız oldu."),
        ["verdict.target_blocked.step1"] = (
            "Verify the target hostname, port, and whether the remote service is online.",
            "Hedef alan adını, portu ve uzak servisin çevrimiçi olup olmadığını doğrulayın."),
        ["verdict.target_blocked.step2"] = (
            "Check local firewall or proxy rules for outbound connections on the target port.",
            "Hedef porttaki giden bağlantılar için yerel güvenlik duvarı veya proxy kurallarını kontrol edin."),

        ["report.verdict"] = ("Diagnostic Verdict", "Teşhis Sonucu"),
        ["report.next_steps"] = ("Recommended Next Steps", "Önerilen Sonraki Adımlar"),
        ["report.checks"] = ("Diagnostic Checks", "Teşhis Kontrolleri"),
        ["report.generated"] = ("Generated", "Oluşturulma"),
        ["report.target"] = ("Target", "Hedef"),
        ["report.os"] = ("Platform", "Platform"),
        ["report.duration"] = ("Total Duration", "Toplam Süre"),
        ["report.redacted"] = ("Privacy Redaction", "Gizlilik Maskeleme"),
        ["report.on"] = ("Enabled", "Açık"),
        ["report.off"] = ("Disabled", "Kapalı"),
        ["report.cause"] = ("Probable Cause", "Olası Neden"),
        ["report.action"] = ("Suggested Check", "Önerilen Kontrol"),
        ["report.methodology"] = (
            "Methodology: Mihenk reports only directly observed measurements (ICMP, UDP DNS, TCP, TLS/HTTP). A non-responding gateway is reported as Unknown because some routers block ICMP ping by policy. External failures do not imply a specific third-party fault.",
            "Yöntem: Mihenk yalnızca doğrudan gözlemlenen ölçümleri (ICMP, UDP DNS, TCP, TLS/HTTP) raporlar. Ping'e yanıt vermeyen bir ağ geçidi, bazı yönlendiriciler politika gereği ICMP'yi engellediğinden Bilinmiyor olarak raporlanır. Dış erişim hataları belirli bir üçüncü taraf arızası iddia etmez.")
    };

    public static string Get(string key, DiagnosticLanguage lang)
    {
        if (Table.TryGetValue(key, out var pair))
        {
            return lang == DiagnosticLanguage.Tr ? pair.Tr : pair.En;
        }
        return key;
    }

    public static IReadOnlyCollection<string> AllKeys => Table.Keys;

    public static string StatusLabel(CheckStatus status, DiagnosticLanguage lang) => status switch
    {
        CheckStatus.Pass => Get("status.pass", lang),
        CheckStatus.Warn => Get("status.warn", lang),
        CheckStatus.Fail => Get("status.fail", lang),
        CheckStatus.Skipped => Get("status.skipped", lang),
        _ => Get("status.unknown", lang)
    };
}
