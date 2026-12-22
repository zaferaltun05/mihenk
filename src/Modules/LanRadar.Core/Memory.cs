using System.Text.Json;

namespace LanRadar.Core;

/// <summary>A device seen before. <see cref="Label"/> is the name the user gave it.</summary>
public sealed record Known(string Mac, string Address, string? Name, string? Vendor, DeviceKind Kind, DateTime First, DateTime Last, string? Label = null);

/// <summary>Remembers the devices of each network in one file on this computer. A network is told apart by the address of its router.</summary>
public sealed class Memory(string file)
{
    private readonly Dictionary<string, Dictionary<string, Known>> _networks = Load(file);

    public IReadOnlyDictionary<string, Known> Devices(string network) => _networks.GetValueOrDefault(network) ?? [];

    /// <summary>Stores a finished scan and returns the addresses that were never seen before. The first scan of a network makes nothing new.</summary>
    public IReadOnlySet<string> Store(string network, IEnumerable<Device> devices, DateTime now)
    {
        bool first = !_networks.TryGetValue(network, out var known);
        known ??= _networks[network] = [];
        var added = new HashSet<string>();
        foreach (var d in devices)
        {
            if (known.TryGetValue(d.Mac, out var old))
                known[d.Mac] = old with { Address = d.Address.ToString(), Name = d.Name ?? old.Name, Vendor = d.Vendor ?? old.Vendor, Kind = d.Kind == DeviceKind.Unknown ? old.Kind : d.Kind, Last = now };
            else
            {
                known[d.Mac] = new(d.Mac, d.Address.ToString(), d.Name, d.Vendor, d.Kind, now, now);
                if (!first) added.Add(d.Mac);
            }
        }
        Save();
        return added;
    }

    public void Label(string network, string mac, string? label)
    {
        if (!_networks.TryGetValue(network, out var known) || !known.TryGetValue(mac, out var old)) return;
        known[mac] = old with { Label = string.IsNullOrWhiteSpace(label) ? null : label.Trim() };
        Save();
    }

    public void Forget(string network, string mac)
    {
        if (_networks.TryGetValue(network, out var known) && known.Remove(mac)) Save();
    }

    private static Dictionary<string, Dictionary<string, Known>> Load(string file)
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, Known>>>(File.ReadAllText(file)) ?? [] : []; }
        catch (JsonException)
        {
            File.Move(file, file + ".damaged", true); // kept, so nothing the user typed is lost for good
            return [];
        }
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        File.WriteAllText(file + ".new", JsonSerializer.Serialize(_networks, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(file + ".new", file, true);
    }
}
