using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace NetCheck.Core.Checks;

public sealed record DnsWireResponse(
    ushort TransactionId,
    int ResponseCode,
    IReadOnlyList<IPAddress> Addresses,
    double ElapsedMs);

public static class DnsWireCodec
{
    public static byte[] BuildAQuery(string domain, ushort transactionId)
    {
        if (string.IsNullOrWhiteSpace(domain))
            throw new ArgumentException("Domain cannot be empty.", nameof(domain));

        var labels = domain.Trim('.').Split('.', StringSplitOptions.RemoveEmptyEntries);
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);

        // Header (12 bytes): ID, Flags (RD=1 -> 0x0100), QDCOUNT=1, ANCOUNT=0, NSCOUNT=0, ARCOUNT=0
        Span<byte> header = stackalloc byte[12];
        BinaryPrimitives.WriteUInt16BigEndian(header[0..2], transactionId);
        BinaryPrimitives.WriteUInt16BigEndian(header[2..4], 0x0100);
        BinaryPrimitives.WriteUInt16BigEndian(header[4..6], 1);
        bw.Write(header);

        foreach (var label in labels)
        {
            var bytes = Encoding.ASCII.GetBytes(label);
            if (bytes.Length > 63)
                throw new ArgumentException($"DNS label '{label}' exceeds 63 bytes.", nameof(domain));
            bw.Write((byte)bytes.Length);
            bw.Write(bytes);
        }
        bw.Write((byte)0); // root label

        Span<byte> tail = stackalloc byte[4];
        BinaryPrimitives.WriteUInt16BigEndian(tail[0..2], 1); // QTYPE = A
        BinaryPrimitives.WriteUInt16BigEndian(tail[2..4], 1); // QCLASS = IN
        bw.Write(tail);

        return ms.ToArray();
    }

    public static DnsWireResponse ParseResponse(ReadOnlySpan<byte> data, double elapsedMs)
    {
        if (data.Length < 12)
            throw new FormatException("DNS response is shorter than 12-byte header.");

        ushort txId = BinaryPrimitives.ReadUInt16BigEndian(data[0..2]);
        ushort flags = BinaryPrimitives.ReadUInt16BigEndian(data[2..4]);
        int rcode = flags & 0x000F;
        ushort qdCount = BinaryPrimitives.ReadUInt16BigEndian(data[4..6]);
        ushort anCount = BinaryPrimitives.ReadUInt16BigEndian(data[6..8]);

        int offset = 12;
        for (int i = 0; i < qdCount; i++)
        {
            offset = SkipName(data, offset);
            offset += 4; // QTYPE + QCLASS
            if (offset > data.Length)
                return new DnsWireResponse(txId, rcode, [], elapsedMs);
        }

        var addresses = new List<IPAddress>();
        for (int i = 0; i < anCount && offset < data.Length; i++)
        {
            offset = SkipName(data, offset);
            if (offset + 10 > data.Length) break;

            ushort type = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset, 2));
            offset += 8; // TYPE(2) + CLASS(2) + TTL(4)
            ushort rdLength = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset, 2));
            offset += 2;

            if (offset + rdLength > data.Length) break;

            if (type == 1 && rdLength == 4) // A record
            {
                addresses.Add(new IPAddress(data.Slice(offset, 4)));
            }
            else if (type == 28 && rdLength == 16) // AAAA record
            {
                addresses.Add(new IPAddress(data.Slice(offset, 16)));
            }

            offset += rdLength;
        }

        return new DnsWireResponse(txId, rcode, addresses, elapsedMs);
    }

    private static int SkipName(ReadOnlySpan<byte> data, int offset)
    {
        int safety = 0;
        while (offset < data.Length && safety++ < 128)
        {
            byte len = data[offset];
            if (len == 0) return offset + 1;
            if ((len & 0xC0) == 0xC0) return offset + 2; // compression pointer
            offset += 1 + len;
        }
        return data.Length;
    }

    public static async Task<DnsWireResponse> QueryUdpAsync(
        IPAddress server, string domain, int timeoutMs, CancellationToken ct)
    {
        ushort txId = (ushort)Random.Shared.Next(1, 65535);
        byte[] packet = BuildAQuery(domain, txId);

        using var udp = new UdpClient(server.AddressFamily);
        udp.Connect(server, 53);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        await udp.SendAsync(packet, ct);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeoutMs);

        var received = await udp.ReceiveAsync(timeoutCts.Token);
        sw.Stop();
        return ParseResponse(received.Buffer, sw.Elapsed.TotalMilliseconds);
    }
}
