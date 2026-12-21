using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using HelpdeskKit.Core.Models;
using HelpdeskKit.Core.Privacy;

namespace HelpdeskKit.Core.Bundle;

public sealed record BundleManifestEntry(string FileName, string DescriptionEn, string DescriptionTr, int EstimatedBytes);

public static class SupportBundleBuilder
{
    public static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public static IReadOnlyList<QuickActionInfo> QuickActions { get; } =
    [
        new("flushdns", "Flush DNS Cache", "DNS Önbelleğini Temizle", "ipconfig /flushdns",
            "Clears stale DNS resolver entries without interrupting active connections.",
            "Etkin bağlantıları kesmeden eski DNS çözümleyici kayıtlarını temizler.", false),
        new("displaydns", "Inspect Network Config", "Ağ Yapılandırmasını Oku", "ipconfig /all",
            "Captures full IP, gateway, DHCP, and DNS adapter configuration (read-only).",
            "Tam IP, ağ geçidi, DHCP ve DNS bağdaştırıcı yapılandırmasını okur (salt okunur).", false),
        new("netstat", "Active Listening Ports", "Dinleyen Portları Listele", "netstat -ano",
            "Lists active TCP/UDP connections and listening PIDs (read-only).",
            "Etkin TCP/UDP bağlantıları ve dinleyen süreç ID'lerini listeler (salt okunur).", false),
        new("winsock", "Reset Winsock Catalog", "Winsock Kataloğunu Sıfırla", "netsh winsock reset",
            "Repairs corrupted Windows network socket catalog. Requires Administrator & reboot.",
            "Bozuk Windows ağ soket kataloğunu onarır. Yönetici yetkisi ve yeniden başlatma gerekir.", true)
    ];

    public static string BuildTicketSummary(SystemSnapshot raw, MaskingOptions mask, KitLanguage lang)
    {
        var s = PrivacyMasker.Apply(raw, mask);
        bool tr = lang == KitLanguage.Tr;
        var sb = new StringBuilder();
        sb.AppendLine(tr ? "=== Mihenk Destek Özeti ===" : "=== Mihenk Support Summary ===");
        sb.AppendLine($"{(tr ? "Tarih (UTC)" : "Timestamp (UTC)")}: {s.CollectedAtUtc:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"{(tr ? "İşletim Sistemi" : "OS")}: {s.OsDescription} ({s.OsArchitecture})");
        sb.AppendLine($"{(tr ? "Makine / Kullanıcı" : "Host / User")}: {s.MachineName} / {s.UserName}");
        sb.AppendLine($"{(tr ? "Çalışma Süresi / CPU" : "Uptime / CPU")}: {s.UptimeFormatted} | {s.ProcessorCount} {(tr ? "çekirdek" : "cores")}");
        sb.AppendLine();
        sb.AppendLine(tr ? "[Diskler]" : "[Drives]");
        foreach (var d in s.Drives)
            sb.AppendLine($"- {d.Name} ({d.Format}): {d.FreeGb:0.0} GB {(tr ? "boş" : "free")} / {d.TotalGb:0.0} GB");
        sb.AppendLine();
        sb.AppendLine(tr ? "[Ağ Bağdaştırıcıları]" : "[Network Adapters]");
        foreach (var a in s.Adapters)
            sb.AppendLine($"- {a.Name} ({a.Type}): IP={a.Ipv4} | GW={a.Gateway} | MAC={a.Mac}");
        sb.AppendLine($"DNS: {(s.DnsServers.Count > 0 ? string.Join(", ", s.DnsServers) : "—")}");
        sb.AppendLine($"Proxy: {s.ActiveProxy ?? (tr ? "Yok" : "None")}");
        return sb.ToString();
    }

    public static string BuildHtmlReport(SystemSnapshot raw, MaskingOptions mask, KitLanguage lang)
    {
        var s = PrivacyMasker.Apply(raw, mask);
        bool tr = lang == KitLanguage.Tr;
        string E(string v) => WebUtility.HtmlEncode(v);
        string summaryText = BuildTicketSummary(raw, mask, lang);

        return $$"""
<!DOCTYPE html>
<html lang="{{(tr ? "tr" : "en")}}">
<head><meta charset="utf-8"><title>Mihenk Support Report</title>
<style>
  body { font-family: "Segoe UI", system-ui, sans-serif; background: #11161f; color: #f1f5f9; padding: 32px; margin: 0; }
  .wrap { max-width: 920px; margin: 0 auto; }
  h1 { color: #f97316; margin: 0 0 6px; }
  pre { background: #192231; border: 1px solid #29364d; padding: 18px; border-radius: 10px; overflow-x: auto; font-family: Consolas, monospace; font-size: 13px; line-height: 1.55; }
</style></head>
<body><div class="wrap">
  <h1>Mihenk — {{(tr ? "Destek Paketi Raporu" : "Support Bundle Report")}}</h1>
  <p>{{s.CollectedAtUtc:yyyy-MM-dd HH:mm:ss}} UTC</p>
  <pre>{{E(summaryText)}}</pre>
</div></body></html>
""";
    }

    public static IReadOnlyList<BundleManifestEntry> PreviewManifest(SystemSnapshot raw, MaskingOptions mask, KitLanguage lang, string? actionLog)
    {
        var s = PrivacyMasker.Apply(raw, mask);
        string txt = BuildTicketSummary(raw, mask, lang);
        string json = JsonSerializer.Serialize(s, JsonOpts);
        string html = BuildHtmlReport(raw, mask, lang);

        var list = new List<BundleManifestEntry>
        {
            new("summary.txt", "Ticket-ready masked plain-text summary", "Destek talebine yapıştırılabilir maskeli özet", Encoding.UTF8.GetByteCount(txt)),
            new("system-info.json", "Structured hardware, disk, and network JSON", "Yapılandırılmış donanım, disk ve ağ JSON verisi", Encoding.UTF8.GetByteCount(json)),
            new("report.html", "Standalone visual HTML support report", "Bağımsız görsel HTML destek raporu", Encoding.UTF8.GetByteCount(html))
        };
        if (!string.IsNullOrWhiteSpace(actionLog))
        {
            string maskedLog = PrivacyMasker.MaskText(actionLog, mask, raw.UserName, raw.MachineName);
            list.Add(new("action-output.log", "Captured quick-action console output (masked)", "Çalıştırılan hızlı işlem konsol çıktısı (maskeli)", Encoding.UTF8.GetByteCount(maskedLog)));
        }
        return list;
    }

    public static void CreateZipBundle(string zipPath, SystemSnapshot raw, MaskingOptions mask, KitLanguage lang, string? actionLog = null)
    {
        var masked = PrivacyMasker.Apply(raw, mask);
        if (File.Exists(zipPath)) File.Delete(zipPath);

        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        WriteEntry(zip, "summary.txt", BuildTicketSummary(raw, mask, lang));
        WriteEntry(zip, "system-info.json", JsonSerializer.Serialize(masked, JsonOpts));
        WriteEntry(zip, "report.html", BuildHtmlReport(raw, mask, lang));

        if (!string.IsNullOrWhiteSpace(actionLog))
        {
            string maskedLog = PrivacyMasker.MaskText(actionLog, mask, raw.UserName, raw.MachineName);
            WriteEntry(zip, "action-output.log", maskedLog);
        }
    }

    private static void WriteEntry(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
        writer.Write(content);
    }
}
