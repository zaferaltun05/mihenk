using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using LanRadar.Core;
using PortFinder.Core;
using WinDoctor.Core.Repair;

namespace Mihenk.App;

/// <summary>Devices on the local network and the ports programs wait on.</summary>
internal sealed partial class ModuleBridge
{
    private readonly Memory _devices;
    private readonly Dictionary<string, Device> _live = [];
    private IReadOnlySet<string> _newDevices = new HashSet<string>();
    private IReadOnlyDictionary<int, Owner> _owners = new Dictionary<int, Owner>();
    private CancellationTokenSource? _lanCts;
    private LocalNetwork? _network;
    private string _networkKey = "";

    private async Task<object> ScanDevicesAsync(string? adapter)
    {
        var networks = LocalNetwork.Find();
        var network = networks.FirstOrDefault(n => n.Adapter == adapter) ?? networks.FirstOrDefault();
        if (network is null) return new { networks = Array.Empty<string>(), devices = Array.Empty<object>() };

        var cts = new CancellationTokenSource();
        Interlocked.Exchange(ref _lanCts, cts)?.Cancel();
        var found = await Scanner.Scan(network, new Direct<Device>(d => { if (!cts.IsCancellationRequested) Emit("lan.device", Describe(d, null, false)); }), cts.Token).ConfigureAwait(false);
        lock (_live)
        {
            _network = network;
            _live.Clear();
            foreach (var d in found) _live[d.Mac] = d;
            // The router's hardware address tells two networks with the same numbers apart.
            _networkKey = found.FirstOrDefault(d => d.Address.Equals(network.Gateway))?.Mac ?? network.Gateway.ToString();
            _newDevices = _devices.Store(_networkKey, found, DateTime.Now);
        }
        return Devices(networks);
    }

    private object Devices(IReadOnlyList<LocalNetwork>? networks = null)
    {
        lock (_live)
        {
            var known = _devices.Devices(_networkKey);
            return new
            {
                networks = networks?.Select(n => n.Adapter),
                adapter = _network?.Adapter,
                range = _network?.Range,
                shortened = _network?.Shortened,
                devices = _live.Values.Select(d => Describe(d, known.GetValueOrDefault(d.Mac), _newDevices.Contains(d.Mac)))
                    .Concat(known.Values.Where(k => !_live.ContainsKey(k.Mac)).Select(k => Describe(null, k, false))).ToList(),
            };
        }
    }

    private static object Describe(Device? d, Known? k, bool isNew) => new
    {
        mac = d?.Mac ?? k!.Mac,
        address = d?.Address.ToString() ?? k!.Address,
        name = d?.Name ?? k?.Name,
        label = k?.Label,
        model = d?.Model,
        vendor = d?.Vendor ?? k?.Vendor,
        kind = d is { Kind: not DeviceKind.Unknown } ? d.Kind : k?.Kind ?? DeviceKind.Unknown,
        random = (Convert.ToByte((d?.Mac ?? k!.Mac)[..2], 16) & 2) != 0,
        pingMs = d?.PingMs,
        ports = d?.Ports ?? [],
        web = d is not null && WebPage(d) is not null,
        live = d is not null,
        isNew,
        first = k?.First,
        last = k?.Last,
    };

    private object LabelDevice(string mac, string? label)
    {
        lock (_live) _devices.Label(_networkKey, mac, label);
        return Devices();
    }

    private object ForgetDevice(string mac)
    {
        lock (_live) if (!_live.ContainsKey(mac)) _devices.Forget(_networkKey, mac);
        return Devices();
    }

    /// <summary>Opens only pages of devices the last scan found.</summary>
    private object OpenDevice(string mac)
    {
        lock (_live)
            if (_live.TryGetValue(mac, out var d) && WebPage(d) is { } url) Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        return new { };
    }

    private static string? WebPage(Device d) =>
        d.Ports.Contains(80) ? $"http://{d.Address}/" : d.Ports.Contains(443) ? $"https://{d.Address}/"
        : d.Ports.Contains(8080) ? $"http://{d.Address}:8080/" : d.Ports.Contains(5000) ? $"http://{d.Address}:5000/" : null;

    // ---- ports ---------------------------------------------------------------------------------

    private object ReadPorts()
    {
        var listeners = PortTable.Read();
        var owners = _owners = Owners.Read(listeners.Select(l => l.ProcessId));
        return new
        {
            ports = listeners.GroupBy(l => (l.Protocol, l.Port, l.ProcessId)).OrderBy(g => g.Key.Port).ThenBy(g => g.Key.Protocol).Select(g =>
            {
                var o = owners[g.Key.ProcessId];
                return new
                {
                    protocol = g.Key.Protocol, port = g.Key.Port, pid = o.ProcessId, name = o.Name, path = o.Path, started = o.Started, services = o.Services,
                    addresses = g.Select(l => l.Address.ToString()).Distinct(), local = g.All(l => l.ThisComputerOnly), block = Block(o),
                };
            }).ToList(),
            reserved = ReservedPorts().Select(r => new { from = r.From, to = r.To }),
        };
    }

    /// <summary>Mihenk's own window runs in this component too; closing it would take the window away.</summary>
    private static string Block(Owner o) =>
        o.Name.Equals("msedgewebview2", StringComparison.OrdinalIgnoreCase) || o.ProcessId == Environment.ProcessId ? "own" : JsonNamingPolicy.CamelCase.ConvertName(Owners.Check(o).ToString());

    /// <summary>Closes only a program that was in the list, and only while it is still the same process.</summary>
    private async Task<object> ClosePortOwnerAsync(int pid, bool admin)
    {
        if (!_owners.TryGetValue(pid, out var owner) || Block(owner) != "none") throw new InvalidOperationException("The program is not in the list.");
        if (!admin) return new { outcome = Owners.Close(owner) };
        var r = await RepairRunner.RunScriptAsync("close", Owners.CloseScript(owner)).ConfigureAwait(false);
        return new { outcome = r.Outcome switch { RepairOutcome.Completed => "closed", RepairOutcome.Refused => "refused", _ => "denied" } };
    }

    private static IReadOnlyList<(int From, int To)> ReservedPorts()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "netsh.exe"), "int ipv4 show excludedportrange protocol=tcp") { RedirectStandardOutput = true, CreateNoWindow = true })!;
            return PortTable.ParseReserved(p.StandardOutput.ReadToEnd());
        }
        catch (Win32Exception) { return []; }
    }

    /// <summary>Reports on the calling thread, so nothing arrives after the result.</summary>
    private sealed class Direct<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
