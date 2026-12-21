using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace FilePilot.Core.Exif;

public static class ExifDateReader
{
    public static DateTime? TryReadDateTaken(string filePath)
    {
        try
        {
            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            if (ext is not ".jpg" and not ".jpeg") return null;

            using var fs = File.OpenRead(filePath);
            int maxRead = (int)Math.Min(fs.Length, 131072);
            var buf = new byte[maxRead];
            int read = fs.Read(buf, 0, maxRead);
            return TryParseExifDate(buf.AsSpan(0, read));
        }
        catch
        {
            return null;
        }
    }

    public static DateTime? TryParseExifDate(ReadOnlySpan<byte> data)
    {
        if (data.Length < 16 || data[0] != 0xFF || data[1] != 0xD8) return null;

        int pos = 2;
        while (pos + 4 < data.Length)
        {
            if (data[pos] != 0xFF) { pos++; continue; }
            byte marker = data[pos + 1];
            if (marker is 0xDA or 0xD9) break;
            int len = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(pos + 2, 2));
            if (len < 2 || pos + 2 + len > data.Length) break;

            if (marker == 0xE1 && len > 16)
            {
                var seg = data.Slice(pos + 4, len - 2);
                if (seg.Length > 14 && Encoding.ASCII.GetString(seg[0..6]) == "Exif\0\0")
                {
                    return ParseTiffForDate(seg[6..]);
                }
            }
            pos += 2 + len;
        }
        return null;
    }

    private static DateTime? ParseTiffForDate(ReadOnlySpan<byte> tiff)
    {
        if (tiff.Length < 8) return null;
        bool le = tiff[0] == 0x49 && tiff[1] == 0x49;
        if (!le && !(tiff[0] == 0x4D && tiff[1] == 0x4D)) return null;

        int ifd0 = (int)ReadU32(tiff, 4, le);
        DateTime? found = ScanIfd(tiff, ifd0, le, out int exifIfd);
        if (exifIfd > 0)
        {
            var dtOrig = ScanIfd(tiff, exifIfd, le, out _);
            if (dtOrig.HasValue) return dtOrig;
        }
        return found;
    }

    private static ushort ReadU16(ReadOnlySpan<byte> b, int o, bool le) =>
        le ? BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(o, 2)) : BinaryPrimitives.ReadUInt16BigEndian(b.Slice(o, 2));

    private static uint ReadU32(ReadOnlySpan<byte> b, int o, bool le) =>
        le ? BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(o, 4)) : BinaryPrimitives.ReadUInt32BigEndian(b.Slice(o, 4));

    private static DateTime? ScanIfd(ReadOnlySpan<byte> tiff, int offset, bool le, out int exifSubIfd)
    {
        exifSubIfd = 0;
        if (offset < 0 || offset + 2 > tiff.Length) return null;
        int count = ReadU16(tiff, offset, le);
        for (int i = 0; i < count; i++)
        {
            int entry = offset + 2 + i * 12;
            if (entry + 12 > tiff.Length) break;
            ushort tag = ReadU16(tiff, entry, le);
            uint cnt = ReadU32(tiff, entry + 4, le);
            uint valOff = ReadU32(tiff, entry + 8, le);

            if (tag == 0x8769) // ExifOffset
            {
                exifSubIfd = (int)valOff;
            }
            else if (tag is 0x9003 or 0x0132 && cnt >= 19 && valOff + 19 <= tiff.Length)
            {
                string raw = Encoding.ASCII.GetString(tiff.Slice((int)valOff, 19));
                if (DateTime.TryParseExact(raw, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
                    return dt;
            }
        }
        return null;
    }
}
