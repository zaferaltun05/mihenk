using System.Buffers.Binary;
using System.ComponentModel;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace PortFinder.Core;

public enum Protocol { Tcp, Udp }

public sealed record Listener(Protocol Protocol, IPAddress Address, int Port, int ProcessId)
{
    /// <summary>Programs on other devices cannot reach a loopback address.</summary>
    public bool ThisComputerOnly => IPAddress.IsLoopback(Address);
}

/// <summary>Reads the ports that programs wait on. Uses the Windows IP Helper functions; needs no administrator rights.</summary>
public static partial class PortTable
{
    private const int Inet = 2, Inet6 = 23, TcpListeners = 3, UdpOwners = 1;

    public static IReadOnlyList<Listener> Read() =>
    [
        .. Parse(Load(Protocol.Tcp, Inet), Protocol.Tcp, false), .. Parse(Load(Protocol.Tcp, Inet6), Protocol.Tcp, true),
        .. Parse(Load(Protocol.Udp, Inet), Protocol.Udp, false), .. Parse(Load(Protocol.Udp, Inet6), Protocol.Udp, true),
    ];

    /// <summary>The table is a 32-bit row count followed by rows of fixed size; ports are in network byte order.</summary>
    public static IReadOnlyList<Listener> Parse(ReadOnlySpan<byte> table, Protocol protocol, bool v6)
    {
        // Positions of address, port and process in MIB_TCPROW, MIB_TCP6ROW, MIB_UDPROW and MIB_UDP6ROW (OWNER_PID).
        var (size, address, port, process) = (protocol, v6) switch
        {
            (Protocol.Tcp, false) => (24, 4, 8, 20),
            (Protocol.Tcp, true) => (56, 0, 20, 52),
            (Protocol.Udp, false) => (12, 0, 4, 8),
            _ => (28, 0, 20, 24),
        };
        var result = new List<Listener>();
        if (table.Length < 4) return result;
        int count = BitConverter.ToInt32(table);
        for (int i = 0, at = 4; i < count && at + size <= table.Length; i++, at += size)
        {
            var row = table.Slice(at, size);
            result.Add(new(protocol, new IPAddress(row.Slice(address, v6 ? 16 : 4)), BinaryPrimitives.ReadUInt16BigEndian(row[port..]), BitConverter.ToInt32(row[process..])));
        }
        return result;
    }

    /// <summary>Port ranges that Windows keeps for itself, from <c>netsh int ipv4 show excludedportrange</c>. The text is translated, the numbers are not.</summary>
    public static IReadOnlyList<(int From, int To)> ParseReserved(string netsh) =>
        [.. RangeLine().Matches(netsh).Select(m => (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value))).Where(r => r.Item1 <= r.Item2 && r.Item2 <= 65535)];

    [GeneratedRegex(@"^\s*(\d{1,5})\s+(\d{1,5})\s*\*?\s*$", RegexOptions.Multiline)]
    private static partial Regex RangeLine();

    private static byte[] Load(Protocol protocol, int family)
    {
        int size = 0;
        for (int i = 0; i < 8; i++)
        {
            var buffer = new byte[size];
            uint error = protocol == Protocol.Tcp
                ? GetExtendedTcpTable(buffer, ref size, true, family, TcpListeners, 0)
                : GetExtendedUdpTable(buffer, ref size, true, family, UdpOwners, 0);
            if (error == 0) return buffer;
            if (error != 122) throw new Win32Exception((int)error); // 122: the buffer is too small, size holds the needed one
            size += 1024; // the table can grow between two calls
        }
        throw new Win32Exception(122);
    }

    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedTcpTable(byte[] table, ref int size, bool order, int family, int tableClass, uint reserved);

    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedUdpTable(byte[] table, ref int size, bool order, int family, int tableClass, uint reserved);
}
