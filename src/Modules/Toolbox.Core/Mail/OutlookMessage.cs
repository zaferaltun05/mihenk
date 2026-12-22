using System.Text;

namespace Toolbox.Core.Mail;

/// <summary>
/// Takes the internet header out of an Outlook .msg file. The file is a compound document (a small file system);
/// only what is needed to find that one entry is read. Every index comes from the file, so all of them are checked.
/// </summary>
public static class OutlookMessage
{
    private const uint End = 0xFFFFFFFE;
    private static readonly byte[] Magic = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];

    public static bool Is(ReadOnlySpan<byte> file) => file.StartsWith(Magic);

    /// <summary>Null when the message has no internet header, as with drafts and mail inside one company.</summary>
    public static string? ReadHeaders(byte[] file)
    {
        try { return new Reader(file).Headers(); }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException or OverflowException) { throw new InvalidDataException("The Outlook file is damaged.", e); }
    }

    private sealed class Reader(byte[] file)
    {
        private readonly int _size = 1 << BitConverter.ToUInt16(file, 30);
        private uint[] _fat = [], _miniFat = [];

        public string? Headers()
        {
            if (_size is not (512 or 4096)) throw new ArgumentException("sector size");
            var fatSectors = new List<uint>();
            for (var i = 0; i < 109; i++) fatSectors.Add(U32(76 + i * 4));
            for (uint s = U32(68), n = 0; s < End && n < U32(72); n++)
            {
                for (var i = 0; i < _size / 4 - 1; i++) fatSectors.Add(U32(Offset(s) + i * 4));
                s = U32(Offset(s) + _size - 4);
            }
            _fat = [.. fatSectors.Where(s => s < End - 2).SelectMany(s => Words(Sector(s)))];
            _miniFat = Words(Chain(U32(60)));
            var directory = Chain(U32(48));
            var root = Entry(directory, 0);
            var mini = Chain(root.Start);
            for (var i = 1; i < directory.Length / 128; i++)
            {
                var e = Entry(directory, i);
                if (e.Name is not ("__substg1.0_007D001F" or "__substg1.0_007D001E")) continue;
                var data = e.Length < U32(56) ? MiniChain(mini, e.Start, (int)e.Length) : Chain(e.Start)[..(int)e.Length];
                return (e.Name.EndsWith('F') ? Encoding.Unicode : Encoding.Latin1).GetString(data).TrimEnd('\0');
            }
            return null;
        }

        private uint U32(int at) => BitConverter.ToUInt32(file, at);
        private int Offset(uint sector) => checked((int)(sector + 1) * _size);
        private byte[] Sector(uint sector) => file[Offset(sector)..Math.Min(file.Length, Offset(sector) + _size)];
        private static uint[] Words(byte[] b) { var w = new uint[b.Length / 4]; Buffer.BlockCopy(b, 0, w, 0, w.Length * 4); return w; }

        private byte[] Chain(uint start)
        {
            using var all = new MemoryStream();
            var left = _fat.Length;
            for (var s = start; s < End - 2; s = _fat[s]) { if (left-- < 0) throw new ArgumentException("loop"); all.Write(Sector(s)); }
            return all.ToArray();
        }

        private byte[] MiniChain(byte[] mini, uint start, int length)
        {
            using var all = new MemoryStream();
            var left = _miniFat.Length;
            for (var s = start; s < End - 2; s = _miniFat[s]) { if (left-- < 0) throw new ArgumentException("loop"); all.Write(mini, checked((int)s * 64), Math.Min(64, mini.Length - (int)s * 64)); }
            return all.ToArray()[..length];
        }

        private static (string Name, uint Start, uint Length) Entry(byte[] d, int i)
        {
            var at = i * 128;
            var chars = Math.Clamp(BitConverter.ToUInt16(d, at + 64) - 2, 0, 62);
            return (Encoding.Unicode.GetString(d, at, chars), BitConverter.ToUInt32(d, at + 116), BitConverter.ToUInt32(d, at + 120));
        }
    }
}
