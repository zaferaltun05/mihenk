using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using WinDoctor.Core.Models;

namespace WinDoctor.Core.Reports;

public static class DoctorReportExporter
{
    public static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public static string ToJson(DoctorReport report) => JsonSerializer.Serialize(report, JsonOpts);

    private static string Label(CheckSeverity severity, bool tr) => severity switch
    {
        CheckSeverity.Healthy => tr ? "İyi" : "Healthy",
        CheckSeverity.Warning => tr ? "Dikkat" : "Warning",
        CheckSeverity.Critical => tr ? "Sorun" : "Critical",
        _ => tr ? "Okunamadı" : "Unknown",
    };

    public static string ToHtml(DoctorReport r, DoctorLanguage lang)
    {
        bool tr = lang == DoctorLanguage.Tr;
        string E(string s) => WebUtility.HtmlEncode(s);
        var rows = new StringBuilder();
        foreach (var c in r.Checks)
        {
            string cls = c.Severity.ToString().ToLowerInvariant();
            rows.AppendLine($"""
              <tr>
                <td><span class="b b-{cls}">{E(Label(c.Severity, tr))}</span></td>
                <td><strong>{E(c.Category)}</strong></td>
                <td><code>{E(c.Metric)}</code></td>
                <td>{E(c.Summary)}{(string.IsNullOrEmpty(c.Recommendation) ? "" : $"<div class=\"rec\">{E(c.Recommendation)}</div>")}</td>
              </tr>
            """);
        }

        return $$"""
<!DOCTYPE html>
<html lang="{{(tr ? "tr" : "en")}}">
<head><meta charset="utf-8"><title>Mihenk</title>
<style>
  body { font-family: "Segoe UI", system-ui, sans-serif; background: #0b1320; color: #f1f5f9; margin: 0; padding: 32px; }
  .wrap { max-width: 960px; margin: 0 auto; }
  h1 { color: #0ea5e9; margin: 0 0 6px; }
  .sub { color: #94a3b8; font-size: 13px; margin-bottom: 24px; }
  table { width: 100%; border-collapse: collapse; background: #131f33; border-radius: 10px; overflow: hidden; }
  th, td { padding: 12px 14px; text-align: left; border-bottom: 1px solid #22324d; font-size: 13.5px; vertical-align: top; }
  th { background: #1a2942; font-size: 11px; text-transform: uppercase; color: #94a3b8; }
  .b { font-size: 11px; font-weight: 700; padding: 3px 8px; border-radius: 5px; }
  .b-healthy { background: #10b981; color: #052e16; } .b-warning { background: #f59e0b; color: #1c1917; } .b-critical { background: #f43f5e; color: #fff; }
  .rec { margin-top: 4px; color: #38bdf8; font-size: 12px; }
</style></head>
<body><div class="wrap">
  <h1>{{E(r.Headline)}} ({{r.HealthScore}}/100)</h1>
  <div class="sub">{{E(r.OsVersion)}} · {{r.ScannedAtUtc:yyyy-MM-dd HH:mm}} UTC</div>
  <table>
    <thead><tr><th>{{(tr ? "Durum" : "Status")}}</th><th>{{(tr ? "Kategori" : "Category")}}</th><th>{{(tr ? "Ölçüm" : "Metric")}}</th><th>{{(tr ? "Bulgu" : "Finding")}}</th></tr></thead>
    <tbody>{{rows}}</tbody>
  </table>
</div></body></html>
""";
    }
}
