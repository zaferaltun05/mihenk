using System.Buffers.Binary;
using System.Net;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace LanRadar.Core;

/// <summary>Questions and answers of the small protocols devices use to tell their name. Answers come from other devices, so nothing in them is trusted.</summary>
public static class NameParser
{
    /// <summary>NetBIOS node status: answered by Windows computers and network storage.</summary>
    public static byte[] NetBiosQuery() =>
        [0x4C, 0x52, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0x20, (byte)'C', (byte)'K', .. Enumerable.Repeat((byte)'A', 30), 0, 0, 0x21, 0, 1];

    public static string? NetBiosName(ReadOnlySpan<byte> answer)
    {
        const int start = 57;
        if (answer.Length < start) return null;
        int count = answer[start - 1];
        for (int i = 0; i < count && start + (i + 1) * 18 <= answer.Length; i++)
        {
            var row = answer.Slice(start + i * 18, 18);
            if (row[15] == 0 && (row[16] & 0x80) == 0) return Clean(Encoding.ASCII.GetString(row[..15]));
        }
        return null;
    }

    /// <summary>Asks a device for the name that belongs to its own address (multicast DNS, sent to that device only).</summary>
    public static byte[] ReverseQuery(IPAddress address)
    {
        var bytes = new List<byte> { 0x4C, 0x52, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
        foreach (string label in address.GetAddressBytes().Reverse().Select(b => b.ToString()).Append("in-addr").Append("arpa"))
        {
            bytes.Add((byte)label.Length);
            bytes.AddRange(Encoding.ASCII.GetBytes(label));
        }
        bytes.AddRange([0, 0, 12, 0, 1]);
        return [.. bytes];
    }

    public static string? ReverseName(ReadOnlySpan<byte> answer)
    {
        if (answer.Length < 12) return null;
        int questions = BinaryPrimitives.ReadUInt16BigEndian(answer[4..]), answers = BinaryPrimitives.ReadUInt16BigEndian(answer[6..]), at = 12;
        for (int i = 0; i < questions; i++)
        {
            if (ReadName(answer, ref at) is null) return null;
            at += 4;
        }
        for (int i = 0; i < answers; i++)
        {
            if (ReadName(answer, ref at) is null || at + 10 > answer.Length) return null;
            int type = BinaryPrimitives.ReadUInt16BigEndian(answer[at..]), length = BinaryPrimitives.ReadUInt16BigEndian(answer[(at + 8)..]);
            at += 10;
            if (type == 12) { int data = at; return ReadName(answer, ref data) is { } name ? HostOnly(name) : null; }
            at += length;
        }
        return null;
    }

    /// <summary>The part before the first dot: "printer.fritz.box" gives "printer".</summary>
    public static string? HostOnly(string name) => Clean(name.Split('.')[0]);

    /// <summary>Address of the description from an SSDP answer. Accepted only when it is on the device that answered.</summary>
    public static Uri? DescriptionUrl(string ssdp, IPAddress from)
    {
        foreach (string line in ssdp.Split('\n'))
        {
            if (!line.StartsWith("LOCATION:", StringComparison.OrdinalIgnoreCase)) continue;
            return Uri.TryCreate(line[9..].Trim(), UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttp && url.Host == from.ToString() ? url : null;
        }
        return null;
    }

    public static (string? Name, string? Model) Description(string xml)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var device = XDocument.Load(reader).Descendants().FirstOrDefault(e => e.Name.LocalName == "device");
            string? Get(string name) => device?.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value is { } v ? Clean(v) : null;
            string maker = Get("manufacturer") ?? "", model = Get("modelName") ?? "";
            return (Get("friendlyName"), Clean(model.StartsWith(maker, StringComparison.OrdinalIgnoreCase) ? model : $"{maker} {model}"));
        }
        catch (XmlException) { return (null, null); }
    }

    private static string? ReadName(ReadOnlySpan<byte> data, ref int at)
    {
        var name = new StringBuilder();
        int position = at;
        bool jumped = false;
        for (int steps = 0; steps < 128 && position < data.Length; steps++)
        {
            int length = data[position];
            if (length == 0) { if (!jumped) at = position + 1; return name.ToString(); }
            if ((length & 0xC0) == 0xC0)
            {
                if (position + 1 >= data.Length) return null;
                if (!jumped) at = position + 2;
                jumped = true;
                position = (length & 0x3F) << 8 | data[position + 1];
                continue;
            }
            if (length > 63 || position + 1 + length > data.Length) return null;
            if (name.Length > 0) name.Append('.');
            name.Append(Encoding.UTF8.GetString(data.Slice(position + 1, length)));
            position += 1 + length;
        }
        return null;
    }

    private static string? Clean(string value)
    {
        string text = new string([.. value.Where(c => !char.IsControl(c))]).Trim();
        return text.Length == 0 ? null : text.Length > 60 ? text[..60] : text;
    }
}
