using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using BatteryScope.Core.Models;

namespace BatteryScope.Core.Reports;

public static class BatteryReportExporter
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public static string ToCsv(IReadOnlyList<BatterySnapshot> samples)
    {
        var sb = new StringBuilder();
        sb.AppendLine("TimestampUtc,ChargePct,DesignCapacityMwh,FullChargeCapacityMwh,RemainingMwh,PowerRateMw,VoltageMv,CycleCount,State");
        foreach (var s in samples)
        {
            string state = s.IsCharging ? "Charging" : s.IsDischarging ? "Discharging" : s.IsAcOnline ? "AC" : "Unknown";
            sb.AppendLine(string.Join(",",
                s.SampledAtUtc.ToString("O"),
                s.ChargePercent?.ToString("0.#") ?? "",
                s.DesignCapacityMwh?.ToString() ?? "",
                s.FullChargeCapacityMwh?.ToString() ?? "",
                s.RemainingCapacityMwh?.ToString() ?? "",
                s.PowerRateMw?.ToString() ?? "",
                s.VoltageMv?.ToString() ?? "",
                s.CycleCount?.ToString() ?? "",
                state));
        }
        return sb.ToString();
    }

    public static string ToHtml(BatteryAssessment a, IReadOnlyList<CapacityHistoryPoint> capHistory, BatteryLanguage lang)
    {
        bool tr = lang == BatteryLanguage.Tr;
        string E(string s) => WebUtility.HtmlEncode(s);
        var s = a.Snapshot;
        var insights = string.Join("", a.Insights.Select(i => $"<li>{E(i)}</li>"));

        return $$"""
<!DOCTYPE html>
<html lang="{{(tr ? "tr" : "en")}}">
<head>
<meta charset="utf-8"><title>Mihenk</title>
<style>
  body { font-family: "Segoe UI", system-ui, sans-serif; background: #091311; color: #ecfdf5; margin: 0; padding: 32px; }
  .wrap { max-width: 900px; margin: 0 auto; }
  h1 { margin: 0 0 6px; font-size: 24px; color: #22c55e; }
  .sub { color: #86efac; opacity: .75; font-size: 13px; margin-bottom: 24px; }
  .grid { display: grid; grid-template-columns: repeat(4, 1fr); gap: 12px; margin-bottom: 20px; }
  .card { background: #0f1f1b; border: 1px solid #1e3a32; border-radius: 10px; padding: 14px; }
  .k { font-size: 11px; text-transform: uppercase; color: #94a3b8; }
  .v { font-size: 20px; font-weight: 700; margin-top: 4px; }
  ul { background: #0f1f1b; border: 1px solid #1e3a32; border-radius: 10px; padding: 18px 20px 18px 34px; line-height: 1.6; }
</style>
</head>
<body>
<div class="wrap">
  <h1>{{(tr ? "Batarya Sağlık Raporu" : "Battery Health Report")}}</h1>
  <div class="sub">{{E(a.Summary)}} · {{s.SampledAtUtc:yyyy-MM-dd HH:mm}} UTC</div>
  <div class="grid">
    <div class="card"><div class="k">{{(tr ? "Sağlık" : "Health")}}</div><div class="v">{{(a.HealthPercent.HasValue ? $"{a.HealthPercent:0.#}%" : "—")}}</div></div>
    <div class="card"><div class="k">{{(tr ? "Aşınma" : "Wear")}}</div><div class="v">{{(a.WearPercent.HasValue ? $"{a.WearPercent:0.#}%" : "—")}}</div></div>
    <div class="card"><div class="k">{{(tr ? "Tasarım / Tam Şarj" : "Design / Full")}}</div><div class="v">{{(s.DesignCapacityMwh.HasValue ? $"{s.FullChargeCapacityMwh}/{s.DesignCapacityMwh} mWh" : "—")}}</div></div>
    <div class="card"><div class="k">{{(tr ? "Döngü Sayısı" : "Cycle Count")}}</div><div class="v">{{(s.CycleCount.HasValue ? s.CycleCount.ToString() : "—")}}</div></div>
  </div>
  <ul>{{insights}}</ul>
</div>
</body>
</html>
""";
    }
}
