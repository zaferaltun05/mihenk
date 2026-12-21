using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NetCheck.Core.Localization;
using NetCheck.Core.Models;

namespace NetCheck.Core.Reports;

public static class ReportExporter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public static string ToJson(DiagnosticReport report) => JsonSerializer.Serialize(report, JsonOptions);

    public static string ToHtml(DiagnosticReport report)
    {
        var lang = report.Language.Equals("tr", StringComparison.OrdinalIgnoreCase)
            ? DiagnosticLanguage.Tr
            : DiagnosticLanguage.En;
        string E(string s) => WebUtility.HtmlEncode(s);

        int passCount = report.Checks.Count(c => c.Status == CheckStatus.Pass);
        int warnCount = report.Checks.Count(c => c.Status == CheckStatus.Warn);
        int failCount = report.Checks.Count(c => c.Status == CheckStatus.Fail);

        string verdictClass = report.Verdict.OverallStatus switch
        {
            CheckStatus.Pass => "pass",
            CheckStatus.Warn => "warn",
            CheckStatus.Fail => "fail",
            _ => "unknown"
        };

        var checksHtml = new StringBuilder();
        foreach (var c in report.Checks)
        {
            string cls = c.Status.ToString().ToLowerInvariant();
            string badge = Strings.StatusLabel(c.Status, lang);
            checksHtml.AppendLine($"""
              <article class="check-card status-{cls}">
                <div class="check-head">
                  <div class="check-title-wrap">
                    <span class="badge badge-{cls}">{E(badge)}</span>
                    <h3>{E(c.Name)}</h3>
                  </div>
                  <span class="duration">{c.DurationMs:0.#} ms</span>
                </div>
                <p class="check-summary">{E(c.Summary)}</p>
            """);

            if (c.Details.Count > 0)
            {
                checksHtml.AppendLine("    <dl class=\"detail-grid\">");
                foreach (var d in c.Details)
                {
                    checksHtml.AppendLine($"      <dt>{E(d.Key)}</dt><dd>{E(d.Value)}</dd>");
                }
                checksHtml.AppendLine("    </dl>");
            }

            if (!string.IsNullOrWhiteSpace(c.ProbableCause) || !string.IsNullOrWhiteSpace(c.SuggestedAction))
            {
                checksHtml.AppendLine("    <div class=\"hint-box\">");
                if (!string.IsNullOrWhiteSpace(c.ProbableCause))
                    checksHtml.AppendLine($"      <div><strong>{E(Strings.Get("report.cause", lang))}:</strong> {E(c.ProbableCause)}</div>");
                if (!string.IsNullOrWhiteSpace(c.SuggestedAction))
                    checksHtml.AppendLine($"      <div><strong>{E(Strings.Get("report.action", lang))}:</strong> {E(c.SuggestedAction)}</div>");
                checksHtml.AppendLine("    </div>");
            }
            checksHtml.AppendLine("  </article>");
        }

        var stepsHtml = new StringBuilder();
        foreach (var step in report.Verdict.NextSteps)
        {
            stepsHtml.AppendLine($"      <li>{E(step)}</li>");
        }

        return $$"""
<!DOCTYPE html>
<html lang="{{report.Language}}">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>{{E(Strings.Get("app.title", lang))}}</title>
<style>
  :root {
    --bg: #0b1120; --surface: #111827; --surface-2: #1e293b; --border: #263348;
    --text: #f1f5f9; --muted: #94a3b8; --accent: #06b6d4;
    --pass: #10b981; --warn: #f59e0b; --fail: #f43f5e; --unknown: #8b5cf6; --skipped: #64748b;
  }
  @media (prefers-color-scheme: light) {
    :root {
      --bg: #f8fafc; --surface: #ffffff; --surface-2: #f1f5f9; --border: #e2e8f0;
      --text: #0f172a; --muted: #475569; --accent: #0891b2;
    }
  }
  * { box-sizing: border-box; }
  body { margin: 0; font-family: "Segoe UI Variable", "Segoe UI", system-ui, sans-serif; background: var(--bg); color: var(--text); line-height: 1.5; }
  .wrap { max-width: 1020px; margin: 0 auto; padding: 32px 24px 48px; }
  header { display: flex; justify-content: space-between; align-items: center; gap: 16px; border-bottom: 1px solid var(--border); padding-bottom: 20px; margin-bottom: 24px; }
  .brand { display: flex; align-items: center; gap: 12px; }
  h1 { margin: 0; font-size: 22px; letter-spacing: -0.02em; }
  .sub { color: var(--muted); font-size: 13px; }
  .meta-bar { display: grid; grid-template-columns: repeat(auto-fit, minmax(170px, 1fr)); gap: 12px; margin-bottom: 24px; }
  .meta-item { background: var(--surface); border: 1px solid var(--border); border-radius: 10px; padding: 12px 14px; }
  .meta-label { font-size: 11px; text-transform: uppercase; letter-spacing: 0.06em; color: var(--muted); }
  .meta-val { font-size: 14px; font-weight: 600; margin-top: 2px; word-break: break-word; }
  .verdict { background: var(--surface); border: 1px solid var(--border); border-left: 5px solid var(--accent); border-radius: 12px; padding: 20px 22px; margin-bottom: 28px; }
  .verdict.pass { border-left-color: var(--pass); }
  .verdict.warn { border-left-color: var(--warn); }
  .verdict.fail { border-left-color: var(--fail); }
  .verdict h2 { margin: 0 0 6px; font-size: 19px; }
  .verdict p { margin: 0 0 12px; color: var(--muted); }
  .verdict ul { margin: 6px 0 0; padding-left: 20px; }
  .counters { display: flex; gap: 10px; font-size: 13px; font-weight: 600; }
  .pill { padding: 4px 10px; border-radius: 999px; background: var(--surface-2); border: 1px solid var(--border); }
  .checks { display: grid; gap: 14px; }
  .check-card { background: var(--surface); border: 1px solid var(--border); border-radius: 12px; padding: 16px 18px; }
  .check-head { display: flex; justify-content: space-between; align-items: center; gap: 12px; }
  .check-title-wrap { display: flex; align-items: center; gap: 10px; }
  .check-head h3 { margin: 0; font-size: 15px; }
  .duration { font-size: 12px; color: var(--muted); font-variant-numeric: tabular-nums; }
  .check-summary { margin: 8px 0 0; font-size: 14px; }
  .badge { font-size: 11px; font-weight: 700; padding: 3px 8px; border-radius: 6px; letter-spacing: 0.04em; color: #fff; }
  .badge-pass { background: var(--pass); }
  .badge-warn { background: var(--warn); color: #111827; }
  .badge-fail { background: var(--fail); }
  .badge-unknown { background: var(--unknown); }
  .badge-skipped { background: var(--skipped); }
  .detail-grid { display: grid; grid-template-columns: minmax(140px, 220px) 1fr; gap: 6px 14px; margin: 12px 0 0; padding-top: 10px; border-top: 1px solid var(--border); font-size: 13px; }
  .detail-grid dt { color: var(--muted); }
  .detail-grid dd { margin: 0; font-family: Consolas, "Cascadia Code", monospace; font-size: 12.5px; word-break: break-word; }
  .hint-box { margin-top: 12px; padding: 10px 12px; border-radius: 8px; background: var(--surface-2); font-size: 13px; display: grid; gap: 4px; }
  footer { margin-top: 32px; padding-top: 16px; border-top: 1px solid var(--border); color: var(--muted); font-size: 12px; }
</style>
</head>
<body>
<div class="wrap">
  <header>
    <div class="brand">
      <svg width="36" height="36" viewBox="0 0 512 512" aria-hidden="true"><rect x="16" y="16" width="480" height="480" rx="108" fill="#E0B25C"/><path d="M92 334H132L176 174L232 274L288 174L332 334" fill="none" stroke="#222226" stroke-width="40" stroke-linecap="round" stroke-linejoin="round"/><circle cx="416" cy="334" r="24" fill="#222226"/></svg>
      <div>
        <h1>{{E(Strings.Get("app.title", lang))}}</h1>
        <div class="sub">{{E(Strings.Get("app.tagline", lang))}} · v{{E(report.ToolVersion)}}</div>
      </div>
    </div>
    <div class="counters">
      <span class="pill" style="color:var(--pass)">✓ {{passCount}}</span>
      <span class="pill" style="color:var(--warn)">! {{warnCount}}</span>
      <span class="pill" style="color:var(--fail)">✕ {{failCount}}</span>
    </div>
  </header>

  <section class="meta-bar">
    <div class="meta-item"><div class="meta-label">{{E(Strings.Get("report.target", lang))}}</div><div class="meta-val">{{E(report.TargetHost)}}:{{report.TcpPort}}</div></div>
    <div class="meta-item"><div class="meta-label">{{E(Strings.Get("report.generated", lang))}}</div><div class="meta-val">{{report.GeneratedAtUtc:yyyy-MM-dd HH:mm:ss}} UTC</div></div>
    <div class="meta-item"><div class="meta-label">{{E(Strings.Get("report.duration", lang))}}</div><div class="meta-val">{{report.TotalDurationMs:0.#}} ms</div></div>
    <div class="meta-item"><div class="meta-label">{{E(Strings.Get("report.redacted", lang))}}</div><div class="meta-val">{{E(Strings.Get(report.Redacted ? "report.on" : "report.off", lang))}}</div></div>
  </section>

  <section class="verdict {{verdictClass}}">
    <h2>{{E(report.Verdict.Headline)}}</h2>
    <p>{{E(report.Verdict.Explanation)}}</p>
    <strong>{{E(Strings.Get("report.next_steps", lang))}}</strong>
    <ul>
{{stepsHtml}}    </ul>
  </section>

  <section class="checks">
{{checksHtml}}  </section>

  <footer>{{E(Strings.Get("report.methodology", lang))}}</footer>
</div>
</body>
</html>
""";
    }
}
