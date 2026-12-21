using NetCheck.Core.Models;

namespace NetCheck.Core.Checks;

public interface ICheck
{
    string Id { get; }
    Task<CheckResult> RunAsync(DiagnosticOptions options, DiagnosticContext context, CancellationToken ct);
}

public sealed class DiagnosticContext
{
    public string? PrimaryGateway { get; set; }
    public List<string> SystemDnsServers { get; } = [];
    public bool HasActiveAdapter { get; set; }
    public bool HasIpv6Address { get; set; }
}
