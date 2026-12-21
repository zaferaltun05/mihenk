using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace InternetEvidence.Core.Probes;

public interface IHostResolver
{
    Task<IPAddress?> ResolveAsync(string host, long nowMs, CancellationToken ct);
}

/// <summary>
/// Resolves target hostnames through the OS resolver. Results are cached for 10 minutes; if a
/// refresh fails, the previous address is kept for up to 1 hour so that a DNS failure during an
/// outage does not hide whether the target itself is reachable.
/// </summary>
public sealed class HostResolver(Func<string, CancellationToken, Task<IPAddress[]>>? lookup = null) : IHostResolver
{
    public const long FreshMs = 10 * 60_000;
    public const long StaleMs = 60 * 60_000;
    private const int LookupTimeoutMs = 2000;

    private readonly Func<string, CancellationToken, Task<IPAddress[]>> _lookup =
        lookup ?? ((h, ct) => Dns.GetHostAddressesAsync(h, ct));
    private readonly ConcurrentDictionary<string, (IPAddress Address, long At)> _cache = new(StringComparer.OrdinalIgnoreCase);

    public async Task<IPAddress?> ResolveAsync(string host, long nowMs, CancellationToken ct)
    {
        if (IPAddress.TryParse(host, out var literal)) return literal;
        if (_cache.TryGetValue(host, out var hit) && nowMs - hit.At < FreshMs) return hit.Address;

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(LookupTimeoutMs);
            var all = await _lookup(host, timeout.Token).ConfigureAwait(false);
            var chosen = all.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? all.FirstOrDefault();
            if (chosen is not null)
            {
                _cache[host] = (chosen, nowMs);
                return chosen;
            }
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            // fall through to stale value
        }
        return _cache.TryGetValue(host, out var stale) && nowMs - stale.At < StaleMs ? stale.Address : null;
    }
}
