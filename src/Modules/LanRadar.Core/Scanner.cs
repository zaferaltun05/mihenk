using System.Collections.Concurrent;
using System.Net;

namespace LanRadar.Core;

public static class Scanner
{
    /// <summary>Finds the devices of a network. Each one is reported at once and again when more is known about it.</summary>
    public static async Task<IReadOnlyList<Device>> Scan(LocalNetwork network, IProgress<Device>? found = null, CancellationToken ct = default)
    {
        var announced = Probe.Announced(network.Address, ct);
        var hosts = new ConcurrentQueue<IPAddress>(network.Hosts());
        var byMac = new ConcurrentDictionary<string, IPAddress>();
        var details = new ConcurrentBag<Task<Device>>();

        // The call waits about three seconds for an unused address, so it needs its own threads.
        var workers = Enumerable.Range(0, Math.Min(96, hosts.Count)).Select(_ => Task.Factory.StartNew(() =>
        {
            while (!ct.IsCancellationRequested && hosts.TryDequeue(out var address))
            {
                if (Probe.Mac(address, network.Address) is not { } mac || !byMac.TryAdd(mac, address)) continue;
                found?.Report(Build(mac, address, null, null, null, []));
                details.Add(Look(mac, address));
            }
        }, ct, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
        await Task.WhenAll(workers);
        ct.ThrowIfCancellationRequested();
        return await Task.WhenAll(details);

        async Task<Device> Look(string mac, IPAddress address)
        {
            var ping = Probe.Ping(address);
            var ports = Task.WhenAll(Probe.Ports.Select(async p => (Port: p, Open: await Probe.Open(address, p, ct))));
            var dns = Probe.DnsName(address, ct);
            var netBios = Probe.AskUdp(address, 137, NameParser.NetBiosQuery(), ct);
            var reverse = Probe.AskUdp(address, 5353, NameParser.ReverseQuery(address), ct);
            var open = (await ports).Where(p => p.Open).Select(p => p.Port).ToList();
            var (title, model) = (await announced).GetValueOrDefault(address);
            string? name = address.Equals(network.Address) ? Environment.MachineName
                : title ?? (await reverse is { } r ? NameParser.ReverseName(r) : null) ?? (await netBios is { } n ? NameParser.NetBiosName(n) : null) ?? await dns;
            var device = Build(mac, address, name, model, await ping, open);
            found?.Report(device);
            return device;
        }

        Device Build(string mac, IPAddress address, string? name, string? model, long? ping, IReadOnlyList<int> ports)
        {
            var device = new Device(mac, address, name, model, null, DeviceKind.Unknown, ping, ports);
            string? vendor = device.RandomMac ? null : Vendors.Find(mac);
            return device with { Vendor = vendor, Kind = Guess.Kind(address.Equals(network.Address), address.Equals(network.Gateway), ports, vendor, name, model) };
        }
    }
}
