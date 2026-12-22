using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Toolbox.Core.IpPlan;

/// <summary>An IPv4 network such as 192.168.10.0/24.</summary>
public readonly record struct Subnet(uint Address, int Prefix)
{
    public uint Mask => Prefix == 0 ? 0 : uint.MaxValue << (32 - Prefix);
    public uint Last => Address | ~Mask;
    public long Size => 1L << (32 - Prefix);
    /// <summary>/31 links and /32 single addresses have no network and broadcast address.</summary>
    public long Usable => Prefix >= 31 ? Size : Size - 2;
    public uint FirstHost => Prefix >= 31 ? Address : Address + 1;
    public uint LastHost => Prefix >= 31 ? Last : Last - 1;
    public bool Contains(uint ip) => (ip & Mask) == Address;
    public bool Overlaps(Subnet other) => Address <= other.Last && other.Address <= Last;
    public override string ToString() => $"{Text(Address)}/{Prefix}";

    public static string Text(uint ip) => $"{ip >> 24}.{ip >> 16 & 255}.{ip >> 8 & 255}.{ip & 255}";

    public static uint? Ip(string? text) => text?.Trim() is { } t && t.Count(c => c == '.') == 3 && IPAddress.TryParse(t, out var a) && a.AddressFamily == AddressFamily.InterNetwork
        ? BitConverter.ToUInt32([.. a.GetAddressBytes().Reverse()]) : null;

    /// <summary>Reads "10.0.0.0/24" or "10.0.0.0 255.255.255.0". Host bits are cleared.</summary>
    public static Subnet? Parse(string? text)
    {
        var parts = (text ?? "").Split(['/', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 2 || Ip(parts[0]) is not { } ip) return null;
        int prefix;
        if (Ip(parts[1]) is { } mask) { prefix = uint.PopCount(mask) is var n ? (int)n : 0; if (new Subnet(0, prefix).Mask != mask) return null; }
        else if (!int.TryParse(parts[1], System.Globalization.NumberStyles.None, null, out prefix) || prefix > 32) return null;
        return new Subnet(ip & new Subnet(0, prefix).Mask, prefix);
    }

    /// <summary>Equal parts with a longer prefix; at most 1024 of them.</summary>
    public IReadOnlyList<Subnet> Split(int prefix)
    {
        if (prefix <= Prefix || prefix > 32 || prefix - Prefix > 10) throw new ArgumentOutOfRangeException(nameof(prefix));
        var (start, step) = (Address, 1L << (32 - prefix));
        return [.. Enumerable.Range(0, 1 << (prefix - Prefix)).Select(i => new Subnet((uint)(start + i * step), prefix))];
    }
}

public sealed record Reservation(string Ip, string Name);

public sealed record PlannedNetwork(string Id, string Name, string Cidr, int? Vlan, string? Gateway, string? Note, IReadOnlyList<Reservation> Reservations);

/// <param name="Code">Interface has the words.</param>
public sealed record PlanProblem(string NetworkId, string Code, string Value);

/// <summary>The written plan of a network, kept as a JSON file that also reads well in Git.</summary>
public sealed class PlanStore(string path)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public IReadOnlyList<PlannedNetwork> Load() => File.Exists(path) ? Sort(JsonSerializer.Deserialize<List<PlannedNetwork>>(File.ReadAllText(path), Json) ?? []) : [];

    public void Save(IEnumerable<PlannedNetwork> networks)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".new", JsonSerializer.Serialize(Sort(networks), Json));
        File.Move(path + ".new", path, true);
    }

    public static IReadOnlyList<PlannedNetwork> Sort(IEnumerable<PlannedNetwork> n) => [.. n.OrderBy(x => Subnet.Parse(x.Cidr)?.Address ?? uint.MaxValue).ThenBy(x => Subnet.Parse(x.Cidr)?.Prefix ?? 33)];

    public static IReadOnlyList<PlanProblem> Check(IReadOnlyList<PlannedNetwork> all)
    {
        var list = new List<PlanProblem>();
        for (var i = 0; i < all.Count; i++)
        {
            var n = all[i];
            void Add(string code, string value) => list.Add(new(n.Id, code, value));
            if (Subnet.Parse(n.Cidr) is not { } net) { Add("badNetwork", n.Cidr); continue; }
            foreach (var o in all.Where(o => o.Id != n.Id))
            {
                if (Subnet.Parse(o.Cidr) is { } other && net.Overlaps(other)) Add("overlap", $"{o.Name} ({other})");
                if (n.Vlan is not null && n.Vlan == o.Vlan) Add("sameVlan", o.Name);
            }
            if (n.Vlan is < 1 or > 4094) Add("badVlan", n.Vlan.ToString()!);
            var gateway = Subnet.Ip(n.Gateway);
            if (!string.IsNullOrWhiteSpace(n.Gateway) && !(gateway is { } g && g >= net.FirstHost && g <= net.LastHost)) Add("gatewayOutside", n.Gateway!);
            foreach (var r in n.Reservations)
            {
                if (Subnet.Ip(r.Ip) is not { } ip || ip < net.FirstHost || ip > net.LastHost) Add("addressOutside", r.Ip);
                else if (ip == gateway) Add("addressIsGateway", r.Ip);
            }
            foreach (var twice in n.Reservations.GroupBy(r => Subnet.Ip(r.Ip)).Where(g2 => g2.Key is not null && g2.Count() > 1)) Add("addressTwice", twice.First().Ip);
        }
        return list;
    }

    /// <summary>The lowest usable address nobody has.</summary>
    public static string? NextFree(PlannedNetwork n)
    {
        if (Subnet.Parse(n.Cidr) is not { } net) return null;
        var used = n.Reservations.Select(r => Subnet.Ip(r.Ip)).Append(Subnet.Ip(n.Gateway)).OfType<uint>().ToHashSet();
        for (long ip = net.FirstHost; ip <= net.LastHost; ip++) if (!used.Contains((uint)ip)) return Subnet.Text((uint)ip);
        return null;
    }

    private static readonly string[] Columns = ["network", "cidr", "vlan", "gateway", "note", "ip", "device"];

    public static string ToCsv(IEnumerable<PlannedNetwork> networks)
    {
        var text = new StringBuilder(string.Join(';', Columns)).Append("\r\n");
        foreach (var n in networks)
            foreach (var r in n.Reservations.Count > 0 ? n.Reservations : [new Reservation("", "")])
                text.AppendJoin(';', new[] { n.Name, n.Cidr, n.Vlan?.ToString() ?? "", n.Gateway ?? "", n.Note ?? "", r.Ip, r.Name }.Select(Csv.Field)).Append("\r\n");
        return text.ToString();
    }

    /// <summary>Reads its own CSV, also after Excel saved it with commas.</summary>
    public static IReadOnlyList<PlannedNetwork> FromCsv(string text)
    {
        var rows = Csv.Rows(text.TrimStart('\uFEFF'));
        if (rows.Count == 0 || !rows[0].Select(c => c.Trim().ToLowerInvariant()).SequenceEqual(Columns)) throw new InvalidDataException("The first line must be: " + string.Join(';', Columns));
        return Sort(rows.Skip(1).Where(r => r.Count >= 7 && r.Any(c => c.Length > 0)).GroupBy(r => (r[0], r[1])).Select(g => new PlannedNetwork(Guid.NewGuid().ToString("N"), g.Key.Item1, g.Key.Item2,
            int.TryParse(g.First()[2], out var v) ? v : null, g.First()[3] is { Length: > 0 } gw ? gw : null, g.First()[4] is { Length: > 0 } note ? note : null, [.. g.Where(r => r[5].Length > 0).Select(r => new Reservation(r[5], r[6]))])));
    }
}
