using System.Buffers.Binary;
using System.Text;

namespace InternetEvidence.Core.Probes;

public enum DnsParseStatus { Answered, ServerError, Malformed, Mismatch }

/// <summary>
/// Minimal DNS wire format (RFC 1035) for one A-record question. Only what is needed to
/// measure resolver response time and validate the reply.
/// </summary>
public static class DnsMessage
{
    public const ushort TypeA = 1;
    public const ushort ClassIn = 1;

    /// <summary>Builds a standard query with RD=1 and one question.</summary>
    public static byte[] BuildQuery(ushort id, string name, ushort qtype = TypeA)
    {
        var qname = EncodeName(name);
        var buf = new byte[12 + qname.Length + 4];
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(0), id);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(2), 0x0100); // RD
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(4), 1);      // QDCOUNT
        qname.CopyTo(buf, 12);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(12 + qname.Length), qtype);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(14 + qname.Length), ClassIn);
        return buf;
    }

    /// <summary>
    /// Validates a reply against the query. NOERROR and NXDOMAIN count as answered (the resolver
    /// worked); SERVFAIL/REFUSED/other rcodes are server errors.
    /// </summary>
    public static DnsParseStatus ParseResponse(ReadOnlySpan<byte> reply, ReadOnlySpan<byte> query)
    {
        if (reply.Length < 12 || query.Length < 12) return DnsParseStatus.Malformed;
        if (BinaryPrimitives.ReadUInt16BigEndian(reply) != BinaryPrimitives.ReadUInt16BigEndian(query))
            return DnsParseStatus.Mismatch;

        var flags = BinaryPrimitives.ReadUInt16BigEndian(reply[2..]);
        if ((flags & 0x8000) == 0) return DnsParseStatus.Malformed;               // QR must be 1
        var qdcount = BinaryPrimitives.ReadUInt16BigEndian(reply[4..]);
        if (qdcount != 1) return DnsParseStatus.Mismatch;

        // The question section must echo ours (case-insensitive name, same type/class).
        var questionLen = query.Length - 12;
        if (reply.Length < 12 + questionLen) return DnsParseStatus.Malformed;
        if (!EqualsIgnoreAsciiCase(reply.Slice(12, questionLen), query.Slice(12, questionLen)))
            return DnsParseStatus.Mismatch;

        var rcode = flags & 0x000F;
        return rcode is 0 or 3 ? DnsParseStatus.Answered : DnsParseStatus.ServerError;
    }

    public static byte[] EncodeName(string name)
    {
        var trimmed = name.Trim().TrimEnd('.');
        if (trimmed.Length is 0 or > 253) throw new ArgumentException("Invalid DNS name", nameof(name));
        var parts = trimmed.Split('.');
        var bytes = new List<byte>(trimmed.Length + 2);
        foreach (var p in parts)
        {
            var label = Encoding.ASCII.GetBytes(p);
            if (label.Length is 0 or > 63) throw new ArgumentException("Invalid DNS label", nameof(name));
            bytes.Add((byte)label.Length);
            bytes.AddRange(label);
        }
        bytes.Add(0);
        return [.. bytes];
    }

    private static bool EqualsIgnoreAsciiCase(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        if (a.Length != b.Length) return false;
        for (var i = 0; i < a.Length; i++)
        {
            var x = a[i] is >= (byte)'A' and <= (byte)'Z' ? (byte)(a[i] | 0x20) : a[i];
            var y = b[i] is >= (byte)'A' and <= (byte)'Z' ? (byte)(b[i] | 0x20) : b[i];
            if (x != y) return false;
        }
        return true;
    }
}
