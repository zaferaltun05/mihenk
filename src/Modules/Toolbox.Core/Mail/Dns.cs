using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Toolbox.Core.Mail;

public interface ITextLookup
{
    /// <summary>TXT records of a name; empty when there are none.</summary>
    IReadOnlyList<string> Text(string name);
    bool HasMail(string name);
}

/// <summary>Asks the DNS server Windows is set to use.</summary>
public sealed class WindowsDns : ITextLookup
{
    private const ushort Mx = 15, Txt = 16;

    public IReadOnlyList<string> Text(string name) => Query(name, Txt, data =>
    {
        var parts = Marshal.ReadInt32(data);
        // DNS_TXT_DATA: a count, then an array of string pointers.
        return string.Concat(Enumerable.Range(0, parts).Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(data, IntPtr.Size * (i + 1)))));
    });

    public bool HasMail(string name) => Query(name, Mx, data => Marshal.PtrToStringUni(Marshal.ReadIntPtr(data)) ?? "").Any(h => h.Length > 0 && h != ".");

    private static List<string> Query(string name, ushort type, Func<IntPtr, string> read)
    {
        var status = DnsQuery(name, type, 0, IntPtr.Zero, out var first, IntPtr.Zero);
        if (status is 9003 or 9501) return []; // the name or the record does not exist
        if (status != 0) throw new Win32Exception(status);
        try
        {
            var list = new List<string>();
            var header = IntPtr.Size * 2 + 16; // next, name, type, length, flags, ttl, reserved
            for (var r = first; r != IntPtr.Zero; r = Marshal.ReadIntPtr(r))
                if ((ushort)Marshal.ReadInt16(r, IntPtr.Size * 2) == type) list.Add(read(r + header));
            return list;
        }
        finally { DnsFree(first, 1); }
    }

    [DllImport("dnsapi.dll", EntryPoint = "DnsQuery_W", CharSet = CharSet.Unicode)]
    private static extern int DnsQuery(string name, ushort type, uint options, IntPtr extra, out IntPtr results, IntPtr reserved);
    [DllImport("dnsapi.dll", EntryPoint = "DnsRecordListFree")]
    private static extern void DnsFree(IntPtr list, int type);
}
