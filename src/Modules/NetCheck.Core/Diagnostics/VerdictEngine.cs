using NetCheck.Core.Localization;
using NetCheck.Core.Models;

namespace NetCheck.Core.Diagnostics;

public static class VerdictEngine
{
    public static DiagnosticVerdict Evaluate(IReadOnlyList<CheckResult> results, DiagnosticLanguage lang)
    {
        CheckStatus GetStatus(string id) =>
            results.FirstOrDefault(r => r.Id.Equals(id, StringComparison.OrdinalIgnoreCase))?.Status ?? CheckStatus.Unknown;

        var adapter = GetStatus("adapter");
        var gateway = GetStatus("gateway");
        var dns = GetStatus("dns");
        var ping = GetStatus("ping");
        var tcp = GetStatus("tcp");
        var http = GetStatus("http");

        if (adapter == CheckStatus.Fail)
        {
            return new DiagnosticVerdict
            {
                Code = "NO_ADAPTER",
                OverallStatus = CheckStatus.Fail,
                Headline = Strings.Get("verdict.no_adapter.headline", lang),
                Explanation = Strings.Get("verdict.no_adapter.explanation", lang),
                NextSteps = [Strings.Get("verdict.no_adapter.step1", lang), Strings.Get("verdict.no_adapter.step2", lang)]
            };
        }

        if (gateway is CheckStatus.Fail or CheckStatus.Unknown && ping == CheckStatus.Fail && dns == CheckStatus.Fail)
        {
            if (gateway == CheckStatus.Fail)
            {
                return new DiagnosticVerdict
                {
                    Code = "LOCAL_DOWN",
                    OverallStatus = CheckStatus.Fail,
                    Headline = Strings.Get("verdict.local_down.headline", lang),
                    Explanation = Strings.Get("verdict.local_down.explanation", lang),
                    NextSteps = [Strings.Get("verdict.local_down.step1", lang), Strings.Get("verdict.local_down.step2", lang)]
                };
            }

            return new DiagnosticVerdict
            {
                Code = "INTERNET_DOWN",
                OverallStatus = CheckStatus.Fail,
                Headline = Strings.Get("verdict.internet_down.headline", lang),
                Explanation = Strings.Get("verdict.internet_down.explanation", lang),
                NextSteps = [Strings.Get("verdict.internet_down.step1", lang), Strings.Get("verdict.internet_down.step2", lang)]
            };
        }

        if (dns == CheckStatus.Fail && ping is CheckStatus.Pass or CheckStatus.Warn)
        {
            return new DiagnosticVerdict
            {
                Code = "DNS_BROKEN",
                OverallStatus = CheckStatus.Fail,
                Headline = Strings.Get("verdict.dns_broken.headline", lang),
                Explanation = Strings.Get("verdict.dns_broken.explanation", lang),
                NextSteps = [Strings.Get("verdict.dns_broken.step1", lang), Strings.Get("verdict.dns_broken.step2", lang)]
            };
        }

        // Distinguish firewall-blocked ICMP when DNS + TCP/HTTP work (NOT an internet outage!)
        if (ping == CheckStatus.Fail && (tcp == CheckStatus.Pass || http == CheckStatus.Pass))
        {
            return new DiagnosticVerdict
            {
                Code = "DEGRADED",
                OverallStatus = CheckStatus.Warn,
                Headline = Strings.Get("verdict.degraded.headline", lang),
                Explanation = lang == DiagnosticLanguage.Tr
                    ? "ICMP ping engellenmiş görünüyor ancak TCP/HTTPS bağlantısı çalışıyor. Genel internet erişimi mevcut."
                    : "ICMP ping appears blocked by firewall/policy, but TCP/HTTPS succeeded. General internet access is working.",
                NextSteps = [Strings.Get("verdict.degraded.step1", lang)]
            };
        }

        if (ping == CheckStatus.Fail && tcp == CheckStatus.Fail && http == CheckStatus.Fail)
        {
            return new DiagnosticVerdict
            {
                Code = "INTERNET_DOWN",
                OverallStatus = CheckStatus.Fail,
                Headline = Strings.Get("verdict.internet_down.headline", lang),
                Explanation = Strings.Get("verdict.internet_down.explanation", lang),
                NextSteps = [Strings.Get("verdict.internet_down.step1", lang), Strings.Get("verdict.internet_down.step2", lang)]
            };
        }

        if (tcp == CheckStatus.Fail || http == CheckStatus.Fail)
        {
            return new DiagnosticVerdict
            {
                Code = "TARGET_BLOCKED",
                OverallStatus = CheckStatus.Fail,
                Headline = Strings.Get("verdict.target_blocked.headline", lang),
                Explanation = Strings.Get("verdict.target_blocked.explanation", lang),
                NextSteps = [Strings.Get("verdict.target_blocked.step1", lang), Strings.Get("verdict.target_blocked.step2", lang)]
            };
        }

        bool anyWarn = results.Any(r => r.Status == CheckStatus.Warn);
        if (anyWarn)
        {
            return new DiagnosticVerdict
            {
                Code = "DEGRADED",
                OverallStatus = CheckStatus.Warn,
                Headline = Strings.Get("verdict.degraded.headline", lang),
                Explanation = Strings.Get("verdict.degraded.explanation", lang),
                NextSteps = [Strings.Get("verdict.degraded.step1", lang), Strings.Get("verdict.degraded.step2", lang)]
            };
        }

        return new DiagnosticVerdict
        {
            Code = "HEALTHY",
            OverallStatus = CheckStatus.Pass,
            Headline = Strings.Get("verdict.healthy.headline", lang),
            Explanation = Strings.Get("verdict.healthy.explanation", lang),
            NextSteps = [Strings.Get("verdict.healthy.step1", lang)]
        };
    }
}
