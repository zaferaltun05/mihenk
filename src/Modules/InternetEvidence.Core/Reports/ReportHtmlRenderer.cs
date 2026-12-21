using System.Globalization;
using System.Reflection;
using System.Text;
using InternetEvidence.Core.Localization;
using InternetEvidence.Core.Models;

namespace InternetEvidence.Core.Reports;

/// <summary>
/// Renders a self-contained, print-ready HTML report (A4, inline SVG charts, embedded CSS).
/// The app prints it to PDF with WebView2. All text is HTML-encoded.
/// </summary>
public sealed class ReportHtmlRenderer(Strings s, TimeZoneInfo tz)
{
    private static readonly string Css = LoadCss();
    private static readonly string[] Palette = ["#2563eb", "#d97706", "#059669", "#7c3aed", "#db2777", "#0891b2", "#65a30d", "#dc2626"];
    private readonly CultureInfo _c = s.Culture;

    public string Render(ReportModel m)
    {
        var sb = new StringBuilder(64 * 1024);
        sb.Append($"<!DOCTYPE html><html lang=\"{s.Lang}\"><head><meta charset=\"utf-8\"><title>{E(s["report.title"])}</title><style>{Css}</style></head><body>");

        // Header
        sb.Append("<header class=\"report-header\">");
        sb.Append($"<div class=\"brand\" lang=\"en\">{E(s["app.name"])}</div><h1>{E(s["report.title"])}</h1>");
        sb.Append("<dl class=\"meta\">");
        Meta(sb, s["report.period"], $"{DateTime(m.From)} – {DateTime(m.To)}");
        Meta(sb, s["report.generated"], DateTime(m.GeneratedAt));
        Meta(sb, "", s.Format("report.version", m.AppVersion));
        sb.Append("</dl></header>");

        // Summary
        var sum = m.Summary;
        sb.Append($"<section><h2>{E(s["report.summary"])}</h2><div class=\"kpis\">");
        Kpi(sb, s["report.uptime"], Pct(sum.UptimePct), s["report.uptime.note"]);
        Kpi(sb, s["report.outages"], sum.OutageCount.ToString(_c), null);
        Kpi(sb, s["report.outageTotal"], s.Duration(sum.OutageTotalMs), null);
        Kpi(sb, s["report.longest"], sum.OutageCount > 0 ? s.Duration(sum.LongestOutageMs) : "—", null);
        Kpi(sb, s["report.measured"], s.Duration(sum.MeasuredMs), null);
        Kpi(sb, s["report.gaps"], s.Duration(sum.GapMs), null);
        sb.Append("</div>");
        StateBar(sb, sum);
        sb.Append("</section>");

        // Charts
        sb.Append("<section class=\"charts\">");
        Chart(sb, m, s["report.chart.rtt"], loss: false);
        Chart(sb, m, s["report.chart.loss"], loss: true);
        sb.Append("</section>");

        // Targets
        sb.Append($"<section><h2>{E(s["report.targets"])}</h2><table class=\"data\"><thead><tr>");
        foreach (var h in new[] { "target", "type", "address", "sent", "loss", "avg", "p95", "max", "jitter" })
            sb.Append($"<th>{E(s["report.col." + h])}</th>");
        sb.Append("</tr></thead><tbody>");
        var byId = sum.Targets.ToDictionary(t => t.TargetId);
        foreach (var t in m.Targets)
        {
            var st = byId[t.Id];
            sb.Append("<tr>");
            sb.Append($"<td>{E(t.Label)}</td><td>{E(s["report.kind." + Storage.Codes.ToCode(t.Kind)])} · {E(s["report.role." + Storage.Codes.ToCode(t.Role)])}</td>");
            sb.Append($"<td class=\"mono\">{E(t.ResolvedAddress ?? t.Host ?? s["report.auto"])}</td>");
            sb.Append($"<td class=\"num\">{st.Sent.ToString("N0", _c)}</td><td class=\"num\">{Pct(st.LossPct)}</td>");
            sb.Append($"<td class=\"num\">{Ms(st.RttAvgMs)}</td><td class=\"num\">{Ms(st.RttP95Ms)}</td><td class=\"num\">{Ms(st.RttMaxMs)}</td><td class=\"num\">{Ms(st.JitterMs)}</td>");
            sb.Append("</tr>");
        }
        sb.Append("</tbody></table></section>");

        // Outages
        sb.Append($"<section class=\"break-before\"><h2>{E(s["report.outageList"])}</h2>");
        if (m.Outages.Count == 0)
            sb.Append($"<p class=\"empty\">{E(s["report.outageList.none"])}</p>");
        else
        {
            if (m.OutageTotal > m.Outages.Count)
                sb.Append($"<p class=\"note\">{E(s.Format("report.outageList.truncated", m.Outages.Count, m.OutageTotal))}</p>");
            sb.Append("<table class=\"data\"><thead><tr>");
            foreach (var h in new[] { "start", "end", "duration", "kind", "gateway" }) sb.Append($"<th>{E(s["report.col." + h])}</th>");
            sb.Append("</tr></thead><tbody>");
            foreach (var o in m.Outages)
            {
                var end = o.EndTs is { } e ? DateTime(e) + (o.EndConfirmed ? "" : $" ({s["report.endUnconfirmed"]})") : s["report.ongoing"];
                sb.Append($"<tr><td>{E(DateTime(o.StartTs))}</td><td>{E(end)}</td><td class=\"num\">{E(s.Duration(o.DurationMs))}</td>");
                sb.Append($"<td><span class=\"tag tag-{Storage.Codes.ToCode(o.Kind)}\">{E(s["outage." + Storage.Codes.ToCode(o.Kind)])}</span>");
                sb.Append($"<div class=\"detail\">{E(s["outage.detail." + Storage.Codes.ToCode(o.Kind)])}</div></td>");
                sb.Append($"<td>{E(s["gateway." + o.GatewayStatus])}</td></tr>");
            }
            sb.Append("</tbody></table>");
        }
        sb.Append("</section>");

        // Gaps
        sb.Append($"<section><h2>{E(s["report.gapList"])}</h2>");
        if (m.Gaps.Count == 0) sb.Append($"<p class=\"empty\">{E(s["report.gapList.none"])}</p>");
        else
        {
            sb.Append($"<table class=\"data\"><thead><tr><th>{E(s["report.col.start"])}</th><th>{E(s["report.col.end"])}</th><th>{E(s["report.col.duration"])}</th><th>{E(s["report.col.reason"])}</th></tr></thead><tbody>");
            foreach (var g in m.Gaps)
                sb.Append($"<tr><td>{E(DateTime(g.StartTs))}</td><td>{E(DateTime(g.EndTs))}</td><td class=\"num\">{E(s.Duration(g.EndTs - g.StartTs))}</td><td>{E(s["gap." + Storage.Codes.ToCode(g.Reason)])}</td></tr>");
            sb.Append("</tbody></table>");
        }
        sb.Append("</section>");

        // Method & limitations
        sb.Append($"<section class=\"method\"><h2>{E(s["report.method"])}</h2>");
        sb.Append($"<p>{E(s.Format("report.method.text", m.Settings.IntervalSec, m.Settings.TimeoutMs, m.Settings.OutageConfirmCycles))}</p>");
        sb.Append($"<h3>{E(s["report.limits"])}</h3><ul>");
        for (var i = 1; i <= 4; i++) sb.Append($"<li>{E(s["report.limits." + i])}</li>");
        sb.Append($"</ul><p class=\"disclaimer\">{E(s["report.disclaimer"])}</p></section>");

        sb.Append($"<footer>{E(s["report.footer"])}</footer></body></html>");
        return sb.ToString();
    }

    private void StateBar(StringBuilder sb, Summary sum)
    {
        var total = sum.StateMs.Values.Sum();
        if (total == 0) return;
        sb.Append($"<h3>{E(s["report.states"])}</h3><div class=\"statebar\" role=\"img\">");
        foreach (var (state, ms) in sum.StateMs.Where(kv => kv.Value > 0))
            sb.Append($"<span class=\"seg st-{state}\" style=\"width:{(ms * 100.0 / total).ToString("0.###", CultureInfo.InvariantCulture)}%\"></span>");
        sb.Append("</div><ul class=\"legend\">");
        foreach (var (state, ms) in sum.StateMs.Where(kv => kv.Value > 0))
            sb.Append($"<li><i class=\"st-{state}\"></i>{E(s["state." + state])}: {E(s.Duration(ms))} ({Pct(ms * 100.0 / total, "0.0")})</li>");
        sb.Append("</ul>");
    }

    private void Chart(StringBuilder sb, ReportModel m, string title, bool loss)
    {
        const double W = 700, H = 170, L = 44, R = 8, T = 8, B = 24;
        double pw = W - L - R, ph = H - T - B;
        double X(long ts) => L + (ts - m.From) * pw / (m.To - m.From);

        sb.Append($"<figure><figcaption>{E(title)}</figcaption>");
        var series = m.Series.Series.Where(x => x.Points.Count > 0).ToList();
        if (series.Count == 0)
        {
            sb.Append($"<p class=\"empty\">{E(s["report.chart.empty"])}</p></figure>");
            return;
        }

        // Values
        List<(long T, double V)> combinedLoss = [];
        if (loss)
            combinedLoss = series.SelectMany(x => x.Points).GroupBy(p => p.T).OrderBy(g => g.Key)
                .Select(g => (g.Key, g.Sum(p => p.Sent) == 0 ? 0 : (g.Sum(p => p.Sent) - g.Sum(p => p.Received)) * 100.0 / g.Sum(p => p.Sent))).ToList();
        var max = loss ? Math.Max(1, combinedLoss.Max(v => v.V)) : series.SelectMany(x => x.Points).Max(p => p.RttAvgMs ?? 0);
        var yMax = NiceCeiling(loss ? Math.Min(100, max) : Math.Max(1, max));
        if (loss) yMax = Math.Min(100, yMax);
        double Y(double v) => T + ph - Math.Min(v, yMax) * ph / yMax;

        var inv = CultureInfo.InvariantCulture;
        string F(double v) => v.ToString("0.#", inv);
        sb.Append($"<svg viewBox=\"0 0 {W} {H}\" width=\"100%\" xmlns=\"http://www.w3.org/2000/svg\" font-size=\"9\">");

        // gaps and outages
        foreach (var g in m.Gaps)
        {
            double x0 = Math.Max(L, X(g.StartTs)), x1 = Math.Min(W - R, X(g.EndTs));
            if (x1 > x0) sb.Append($"<rect class=\"gap\" x=\"{F(x0)}\" y=\"{T}\" width=\"{F(Math.Max(0.6, x1 - x0))}\" height=\"{ph}\"/>");
        }
        foreach (var o in m.Outages)
        {
            double x0 = Math.Max(L, X(o.StartTs)), x1 = Math.Min(W - R, X(o.EndTs ?? m.GeneratedAt));
            if (x1 > x0 - 0.1) sb.Append($"<rect class=\"outage\" x=\"{F(x0)}\" y=\"{T}\" width=\"{F(Math.Max(0.8, x1 - x0))}\" height=\"{ph}\"/>");
        }

        // grid + y labels
        for (var i = 0; i <= 4; i++)
        {
            var v = yMax * i / 4;
            var y = Y(v);
            sb.Append($"<line class=\"grid\" x1=\"{L}\" x2=\"{W - R}\" y1=\"{F(y)}\" y2=\"{F(y)}\"/>");
            sb.Append($"<text x=\"{L - 4}\" y=\"{F(y + 3)}\" text-anchor=\"end\">{E(v.ToString("0.##", _c))}</text>");
        }
        // x labels
        for (var i = 0; i <= 4; i++)
        {
            var ts = m.From + (m.To - m.From) * i / 4;
            var anchor = i == 0 ? "start" : i == 4 ? "end" : "middle";
            sb.Append($"<text x=\"{F(X(ts))}\" y=\"{H - 6}\" text-anchor=\"{anchor}\">{E(AxisTime(ts, m.To - m.From))}</text>");
        }

        var bucketMs = m.Series.BucketSec * 1000L;
        if (loss)
        {
            var bw = Math.Max(0.8, bucketMs * pw / (m.To - m.From) - 0.4);
            foreach (var (t, v) in combinedLoss.Where(p => p.V > 0))
                sb.Append($"<rect class=\"lossbar\" x=\"{F(X(t))}\" y=\"{F(Y(v))}\" width=\"{F(bw)}\" height=\"{F(T + ph - Y(v))}\"/>");
        }
        else
        {
            for (var i = 0; i < series.Count; i++)
            {
                var color = Palette[i % Palette.Length];
                var path = new StringBuilder();
                long prevT = long.MinValue;
                foreach (var p in series[i].Points)
                {
                    if (p.RttAvgMs is not { } v) { prevT = long.MinValue; continue; }
                    // prevT starts at MinValue: compare explicitly, the subtraction would overflow
                    var start = prevT == long.MinValue || p.T - prevT > bucketMs;
                    path.Append(start ? 'M' : 'L').Append(F(X(p.T + bucketMs / 2))).Append(',').Append(F(Y(v))).Append(' ');
                    if (start) path.Append("l0,0 "); // with round caps an isolated point still shows as a dot
                    prevT = p.T;
                }
                sb.Append($"<path d=\"{path}\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.2\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>");
            }
        }
        sb.Append($"<line class=\"axis\" x1=\"{L}\" x2=\"{W - R}\" y1=\"{T + ph}\" y2=\"{T + ph}\"/></svg>");

        // legend
        sb.Append("<ul class=\"legend\">");
        if (!loss)
        {
            var labels = m.Targets.ToDictionary(t => t.Id, t => t.Label);
            for (var i = 0; i < series.Count; i++)
                sb.Append($"<li><i style=\"background:{Palette[i % Palette.Length]}\"></i>{E(labels.GetValueOrDefault(series[i].TargetId, "#" + series[i].TargetId))}</li>");
        }
        sb.Append($"<li><i class=\"outage\"></i>{E(s["report.chart.legend.outage"])}</li><li><i class=\"gap\"></i>{E(s["report.chart.legend.gap"])}</li></ul></figure>");
    }

    /// <summary>Smallest axis maximum >= v whose quarter (one grid step) is a round number.</summary>
    internal static double NiceCeiling(double v)
    {
        if (v <= 0) return 1;
        var raw = v / 4;
        var mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        foreach (var step in new[] { 1, 1.5, 2, 2.5, 3, 4, 5, 6, 8, 10 })
            if (step * mag >= raw - 1e-12) return step * mag * 4;
        return 40 * mag;
    }

    private DateTimeOffset Local(long ts) => TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(ts), tz);
    private string DateTime(long ts) => Local(ts).ToString("g", _c);
    private string AxisTime(long ts, long span) => span <= 86_400_000 ? Local(ts).ToString("t", _c) : Local(ts).ToString(s.Lang == "tr" ? "dd.MM HH:mm" : "dd/MM HH:mm", _c);
    private string Ms(double? v) => v is { } x ? x.ToString("0.0", _c) + " ms" : "—";
    /// <summary>Percent in the report language's convention: "12.50%" (en), "%12,50" (tr).</summary>
    private string Pct(double? v, string format = "0.00") =>
        v is not { } x ? "—" : s.Lang == "tr" ? "%" + x.ToString(format, _c) : x.ToString(format, _c) + "%";
    /// <summary>Encodes only markup characters so non-ASCII text (e.g. Turkish) stays readable in the source.</summary>
    internal static string E(string v) => v.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");

    private static void Meta(StringBuilder sb, string k, string v) =>
        sb.Append(k.Length > 0 ? $"<div><dt>{E(k)}</dt><dd>{E(v)}</dd></div>" : $"<div><dd>{E(v)}</dd></div>");

    private static void Kpi(StringBuilder sb, string label, string value, string? note) =>
        sb.Append($"<div class=\"kpi\"><div class=\"kpi-label\">{E(label)}</div><div class=\"kpi-value\">{E(value)}</div>{(note is null ? "" : $"<div class=\"kpi-note\">{E(note)}</div>")}</div>");

    private static string LoadCss()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("InternetEvidence.Core.Reports.report.css")
                           ?? throw new InvalidOperationException("report.css resource missing");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
