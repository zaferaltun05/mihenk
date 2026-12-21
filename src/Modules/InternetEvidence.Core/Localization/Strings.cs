using System.Globalization;

namespace InternetEvidence.Core.Localization;

/// <summary>Backend texts (tray, notifications, PDF report). The UI has its own i18n files.</summary>
public sealed class Strings
{
    public string Lang { get; }
    public CultureInfo Culture { get; }
    private readonly IReadOnlyDictionary<string, string> _map;

    private Strings(string lang, IReadOnlyDictionary<string, string> map)
    {
        Lang = lang;
        Culture = CultureInfo.GetCultureInfo(lang == "tr" ? "tr-TR" : "en-GB");
        _map = map;
    }

    public static readonly Strings En = new("en", EnMap());
    public static readonly Strings Tr = new("tr", TrMap());

    public static Strings For(string? lang) => lang == "tr" ? Tr : En;

    /// <summary>"tr" when the Windows UI language is Turkish, otherwise "en".</summary>
    public static string ResolveSystemLanguage() =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr" ? "tr" : "en";

    public string this[string key] => _map.TryGetValue(key, out var v) ? v : key;

    public string Format(string key, params object[] args) => string.Format(Culture, this[key], args);

    public IEnumerable<string> Keys => _map.Keys;

    /// <summary>Human-readable duration, e.g. "2 h 05 min", "42 s".</summary>
    public string Duration(long ms)
    {
        var t = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        if (t.TotalDays >= 1) return Format("dur.dh", (int)t.TotalDays, t.Hours);
        if (t.TotalHours >= 1) return Format("dur.hm", (int)t.TotalHours, t.Minutes);
        if (t.TotalMinutes >= 1) return Format("dur.ms", (int)t.TotalMinutes, t.Seconds);
        return Format("dur.s", t.Seconds);
    }

    private static Dictionary<string, string> EnMap() => new()
    {
        ["app.name"] = "Mihenk",
        ["tray.open"] = "Open Mihenk",
        ["tray.pause"] = "Pause monitoring",
        ["tray.resume"] = "Resume monitoring",
        ["tray.exit"] = "Exit",
        ["tray.paused"] = "Monitoring paused",
        ["tray.starting"] = "Starting…",
        ["notify.outage.start.title"] = "Connection problem detected",
        ["notify.outage.end.title"] = "Connection restored",
        ["notify.outage.end.body"] = "The problem lasted {0}.",
        ["notify.stillRunning"] = "Mihenk keeps measuring in the background. Use the tray icon to open or exit.",

        ["state.online"] = "Online",
        ["state.degraded"] = "Degraded",
        ["state.dns_down"] = "DNS problem",
        ["state.internet_down"] = "No internet access",
        ["state.local_down"] = "Local network unreachable",
        ["state.no_network"] = "No network connection",
        ["state.unknown"] = "Unknown",

        ["outage.internet"] = "Internet unreachable",
        ["outage.local"] = "Local network unreachable",
        ["outage.no_network"] = "No network connection",
        ["outage.detail.internet"] = "All internet test targets were unreachable.",
        ["outage.detail.local"] = "All internet test targets and the local gateway (modem/router) were unreachable.",
        ["outage.detail.no_network"] = "Windows reported no usable network connection.",
        ["gateway.ok"] = "Gateway responded",
        ["gateway.fail"] = "Gateway did not respond",
        ["gateway.unknown"] = "Gateway status could not be verified",
        ["gateway.mixed"] = "Gateway responded part of the time",

        ["gap.sleep"] = "Computer asleep",
        ["gap.paused"] = "Monitoring paused",
        ["gap.app_not_running"] = "App not running",
        ["gap.stall"] = "Measurement interrupted",

        ["dur.dh"] = "{0} d {1} h",
        ["dur.hm"] = "{0} h {1:00} min",
        ["dur.ms"] = "{0} min {1:00} s",
        ["dur.s"] = "{0} s",

        ["report.title"] = "Internet Connection Report",
        ["report.period"] = "Period",
        ["report.generated"] = "Generated",
        ["report.version"] = "Mihenk {0}",
        ["report.summary"] = "Summary",
        ["report.uptime"] = "Availability",
        ["report.uptime.note"] = "Share of measured time without a confirmed outage.",
        ["report.measured"] = "Measured time",
        ["report.gaps"] = "Not measured",
        ["report.outages"] = "Outages",
        ["report.outageTotal"] = "Total outage time",
        ["report.longest"] = "Longest outage",
        ["report.states"] = "Time by connection state",
        ["report.targets"] = "Measurement targets",
        ["report.col.target"] = "Target",
        ["report.col.type"] = "Type",
        ["report.col.address"] = "Address",
        ["report.col.sent"] = "Sent",
        ["report.col.loss"] = "Loss",
        ["report.col.avg"] = "Avg",
        ["report.col.p95"] = "p95",
        ["report.col.max"] = "Max",
        ["report.col.jitter"] = "Jitter",
        ["report.col.start"] = "Start",
        ["report.col.end"] = "End",
        ["report.col.duration"] = "Duration",
        ["report.col.kind"] = "Kind",
        ["report.col.gateway"] = "Gateway",
        ["report.col.reason"] = "Reason",
        ["report.kind.gateway"] = "Gateway (ICMP)",
        ["report.kind.icmp"] = "Ping (ICMP)",
        ["report.kind.dns"] = "DNS",
        ["report.role.local"] = "local",
        ["report.role.internet"] = "internet",
        ["report.auto"] = "automatic",
        ["report.chart.rtt"] = "Average round-trip time (ms) of internet targets",
        ["report.chart.loss"] = "Packet loss (%) — all internet targets combined",
        ["report.chart.legend.outage"] = "Outage",
        ["report.chart.legend.gap"] = "Not measured",
        ["report.chart.empty"] = "No measurements in this period.",
        ["report.outageList"] = "Outages",
        ["report.outageList.none"] = "No outages were detected in this period.",
        ["report.outageList.truncated"] = "Showing the {0} most recent of {1} outages. Export the CSV for the full list.",
        ["report.endUnconfirmed"] = "monitoring stopped",
        ["report.ongoing"] = "ongoing",
        ["report.gapList"] = "Periods without measurements",
        ["report.gapList.none"] = "Measurements were continuous in this period.",
        ["report.method"] = "Method",
        ["report.method.text"] = "Every {0} s all enabled targets are probed in parallel with a {1} ms timeout. ICMP round-trip times are the values reported by Windows (1 ms resolution); DNS times are measured from query to reply, sent directly to each resolver. Jitter is the mean absolute difference between consecutive successful round-trip times. An outage is recorded only when all internet targets fail in {2} consecutive cycles; a single unresponsive target is never counted as an outage. Start and end times are accurate to ±{0} s.",
        ["report.limits"] = "Limitations",
        ["report.limits.1"] = "ICMP traffic can be rate-limited or deprioritised by networks and targets; it may differ from the latency of other traffic.",
        ["report.limits.2"] = "Problems on this computer (Wi-Fi, VPN, firewall, drivers) are measured too; only the gateway check separates the local network from the internet.",
        ["report.limits.3"] = "Many routers do not answer ICMP. In that case the local network status is reported as not verifiable.",
        ["report.limits.4"] = "No bandwidth (speed) measurement is performed.",
        ["report.disclaimer"] = "This report lists measured facts only. It does not determine the cause of a problem or who is responsible for it.",
        ["report.footer"] = "Created with Mihenk — free and open-source software.",
    };

    private static Dictionary<string, string> TrMap() => new()
    {
        ["app.name"] = "Mihenk",
        ["tray.open"] = "Mihenk'i aç",
        ["tray.pause"] = "Ölçümü duraklat",
        ["tray.resume"] = "Ölçümü sürdür",
        ["tray.exit"] = "Çıkış",
        ["tray.paused"] = "Ölçüm duraklatıldı",
        ["tray.starting"] = "Başlatılıyor…",
        ["notify.outage.start.title"] = "Bağlantı sorunu algılandı",
        ["notify.outage.end.title"] = "Bağlantı yeniden sağlandı",
        ["notify.outage.end.body"] = "Sorun {0} sürdü.",
        ["notify.stillRunning"] = "Mihenk arka planda ölçmeye devam ediyor. Açmak veya çıkmak için tepsi simgesini kullanın.",

        ["state.online"] = "Çevrimiçi",
        ["state.degraded"] = "Kararsız",
        ["state.dns_down"] = "DNS sorunu",
        ["state.internet_down"] = "İnternet erişimi yok",
        ["state.local_down"] = "Yerel ağ erişilemiyor",
        ["state.no_network"] = "Ağ bağlantısı yok",
        ["state.unknown"] = "Belirlenemiyor",

        ["outage.internet"] = "İnternete erişilemedi",
        ["outage.local"] = "Yerel ağa erişilemedi",
        ["outage.no_network"] = "Ağ bağlantısı yoktu",
        ["outage.detail.internet"] = "Tüm internet test hedeflerine ulaşılamadı.",
        ["outage.detail.local"] = "Tüm internet test hedeflerine ve yerel ağ geçidine (modem/yönlendirici) ulaşılamadı.",
        ["outage.detail.no_network"] = "Windows kullanılabilir bir ağ bağlantısı bildirmedi.",
        ["gateway.ok"] = "Ağ geçidi yanıt verdi",
        ["gateway.fail"] = "Ağ geçidi yanıt vermedi",
        ["gateway.unknown"] = "Ağ geçidi durumu doğrulanamadı",
        ["gateway.mixed"] = "Ağ geçidi zaman zaman yanıt verdi",

        ["gap.sleep"] = "Bilgisayar uykudaydı",
        ["gap.paused"] = "Ölçüm duraklatıldı",
        ["gap.app_not_running"] = "Uygulama çalışmıyordu",
        ["gap.stall"] = "Ölçüm kesintiye uğradı",

        ["dur.dh"] = "{0} g {1} sa",
        ["dur.hm"] = "{0} sa {1:00} dk",
        ["dur.ms"] = "{0} dk {1:00} sn",
        ["dur.s"] = "{0} sn",

        ["report.title"] = "İnternet Bağlantı Raporu",
        ["report.period"] = "Dönem",
        ["report.generated"] = "Oluşturulma",
        ["report.version"] = "Mihenk {0}",
        ["report.summary"] = "Özet",
        ["report.uptime"] = "Erişilebilirlik",
        ["report.uptime.note"] = "Ölçülen sürenin doğrulanmış kesinti olmadan geçen bölümü.",
        ["report.measured"] = "Ölçülen süre",
        ["report.gaps"] = "Ölçülmeyen süre",
        ["report.outages"] = "Kesinti",
        ["report.outageTotal"] = "Toplam kesinti süresi",
        ["report.longest"] = "En uzun kesinti",
        ["report.states"] = "Bağlantı durumuna göre süre",
        ["report.targets"] = "Ölçüm hedefleri",
        ["report.col.target"] = "Hedef",
        ["report.col.type"] = "Tür",
        ["report.col.address"] = "Adres",
        ["report.col.sent"] = "Gönderilen",
        ["report.col.loss"] = "Kayıp",
        ["report.col.avg"] = "Ort.",
        ["report.col.p95"] = "p95",
        ["report.col.max"] = "En yüksek",
        ["report.col.jitter"] = "Jitter",
        ["report.col.start"] = "Başlangıç",
        ["report.col.end"] = "Bitiş",
        ["report.col.duration"] = "Süre",
        ["report.col.kind"] = "Tür",
        ["report.col.gateway"] = "Ağ geçidi",
        ["report.col.reason"] = "Neden",
        ["report.kind.gateway"] = "Ağ geçidi (ICMP)",
        ["report.kind.icmp"] = "Ping (ICMP)",
        ["report.kind.dns"] = "DNS",
        ["report.role.local"] = "yerel",
        ["report.role.internet"] = "internet",
        ["report.auto"] = "otomatik",
        ["report.chart.rtt"] = "İnternet hedeflerinin ortalama gidiş-dönüş süresi (ms)",
        ["report.chart.loss"] = "Paket kaybı (%) — tüm internet hedefleri birlikte",
        ["report.chart.legend.outage"] = "Kesinti",
        ["report.chart.legend.gap"] = "Ölçülmedi",
        ["report.chart.empty"] = "Bu dönemde ölçüm yok.",
        ["report.outageList"] = "Kesintiler",
        ["report.outageList.none"] = "Bu dönemde kesinti algılanmadı.",
        ["report.outageList.truncated"] = "{1} kesintinin en yeni {0} tanesi gösteriliyor. Tam liste için CSV dışa aktarın.",
        ["report.endUnconfirmed"] = "ölçüm durdu",
        ["report.ongoing"] = "sürüyor",
        ["report.gapList"] = "Ölçüm yapılmayan dönemler",
        ["report.gapList.none"] = "Bu dönemde ölçüm kesintisiz yapıldı.",
        ["report.method"] = "Yöntem",
        ["report.method.text"] = "Her {0} saniyede bir tüm etkin hedefler {1} ms zaman aşımıyla eşzamanlı olarak ölçülür. ICMP gidiş-dönüş süreleri Windows'un bildirdiği değerlerdir (1 ms çözünürlük); DNS süreleri, sorgu doğrudan her çözümleyiciye gönderilerek sorgudan yanıta kadar ölçülür. Jitter, art arda gelen başarılı gidiş-dönüş süreleri arasındaki farkların mutlak değerlerinin ortalamasıdır. Kesinti yalnızca tüm internet hedefleri art arda {2} döngü boyunca başarısız olduğunda kaydedilir; tek bir hedefin yanıt vermemesi asla kesinti sayılmaz. Başlangıç ve bitiş zamanları ±{0} sn hassasiyetindedir.",
        ["report.limits"] = "Sınırlamalar",
        ["report.limits.1"] = "ICMP trafiği ağlar ve hedefler tarafından sınırlanabilir veya düşük öncelikli işlenebilir; diğer trafiğin gecikmesinden farklı olabilir.",
        ["report.limits.2"] = "Bu bilgisayardaki sorunlar (Wi-Fi, VPN, güvenlik duvarı, sürücüler) da ölçüme yansır; yerel ağ ile internet yalnızca ağ geçidi kontrolüyle ayrılır.",
        ["report.limits.3"] = "Birçok yönlendirici ICMP'ye yanıt vermez. Bu durumda yerel ağ durumu doğrulanamadı olarak raporlanır.",
        ["report.limits.4"] = "Bant genişliği (hız) ölçümü yapılmaz.",
        ["report.disclaimer"] = "Bu rapor yalnızca ölçülen olguları listeler. Bir sorunun nedenini veya sorumlusunu belirlemez.",
        ["report.footer"] = "Mihenk ile oluşturuldu — ücretsiz ve açık kaynaklı yazılım.",
    };
}
