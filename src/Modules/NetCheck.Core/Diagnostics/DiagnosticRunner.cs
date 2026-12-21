using System.Diagnostics;
using System.Runtime.InteropServices;
using NetCheck.Core.Checks;
using NetCheck.Core.Models;

namespace NetCheck.Core.Diagnostics;

public sealed class DiagnosticRunner
{
    private readonly IReadOnlyList<ICheck> _checks;

    public DiagnosticRunner(IReadOnlyList<ICheck>? checks = null)
    {
        _checks = checks ??
        [
            new AdapterCheck(),
            new GatewayCheck(),
            new DnsCheck(),
            new PingCheck(),
            new TracerouteCheck(),
            new MtuCheck(),
            new TcpPortCheck(),
            new HttpTlsCheck(),
            new Ipv6Check(),
            new ProxyCheck()
        ];
    }

    public async Task<DiagnosticReport> RunAsync(
        DiagnosticOptions options,
        Action<CheckResult, int, int>? onCheckCompleted = null,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var context = new DiagnosticContext();
        var results = new List<CheckResult>(_checks.Count);

        for (int i = 0; i < _checks.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var result = await _checks[i].RunAsync(options, context, ct);
            results.Add(result);
            onCheckCompleted?.Invoke(result, i + 1, _checks.Count);
        }

        sw.Stop();
        var verdict = VerdictEngine.Evaluate(results, options.Language);

        return new DiagnosticReport
        {
            ToolVersion = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "0.0.0",
            GeneratedAtUtc = DateTimeOffset.UtcNow,
            OperatingSystem = RuntimeInformation.OSDescription,
            TargetHost = options.TargetHost,
            TcpPort = options.TcpPort,
            Redacted = options.RedactSensitive,
            Language = options.Language == DiagnosticLanguage.Tr ? "tr" : "en",
            TotalDurationMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
            Verdict = verdict,
            Checks = results
        };
    }
}
