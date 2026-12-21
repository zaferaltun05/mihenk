using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Mihenk.App;

public enum TrayGlyph { Online, Degraded, Down, Paused, Unknown }

/// <summary>
/// Draws the app and tray icons from vector shapes so they are crisp at every DPI. The geometry is that of
/// assets/brand/logo-7.svg and, up to 24 px, logo-7-small.svg (thicker line, larger dot, no margin).
/// Tray states share the rounded tile and differ by colour AND mark (logo, exclamation, cross, bars, dots).
/// </summary>
internal static class IconRenderer
{
    private static readonly Color Brass = Color.FromArgb(0xE0, 0xB2, 0x5C);
    private static readonly Color Graphite = Color.FromArgb(0x22, 0x22, 0x26);
    private static readonly Color Red = Color.FromArgb(0xC9, 0x3A, 0x32);
    private static readonly Color Grey = Color.FromArgb(0x74, 0x74, 0x7C);

    public static Bitmap DrawApp(int size) => Draw(size, g =>
    {
        if (size <= 24)
        {
            Tile(g, Brass, 0, 112);
            Line(g, Graphite, 58, (60, 356), (88, 356), (148, 160), (212, 292), (276, 160), (332, 356));
            Dot(g, Graphite, 432, 350, 42);
        }
        else
        {
            Tile(g, Brass, 16, 108);
            Line(g, Graphite, 40, (92, 334), (132, 334), (176, 174), (232, 274), (288, 174), (332, 334));
            Dot(g, Graphite, 416, 334, 24);
        }
    });

    public static Bitmap DrawTray(TrayGlyph glyph, int size) => glyph == TrayGlyph.Online ? DrawApp(size) : Draw(size, g =>
    {
        Tile(g, glyph switch { TrayGlyph.Degraded => Brass, TrayGlyph.Down => Red, _ => Grey }, 0, 112);
        switch (glyph)
        {
            case TrayGlyph.Degraded:
                Line(g, Graphite, 76, (256, 128), (256, 268));
                Dot(g, Graphite, 256, 392, 46);
                break;
            case TrayGlyph.Down:
                Line(g, Color.White, 72, (160, 160), (352, 352));
                Line(g, Color.White, 72, (352, 160), (160, 352));
                break;
            case TrayGlyph.Paused:
                Line(g, Color.White, 72, (184, 160), (184, 352));
                Line(g, Color.White, 72, (328, 160), (328, 352));
                break;
            default:
                foreach (var x in new[] { 120, 256, 392 }) Dot(g, Color.White, x, 256, 42);
                break;
        }
    });

    /// <summary>Runs a drawing in the 512-unit space of the logo files.</summary>
    private static Bitmap Draw(int size, Action<Graphics> paint)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.ScaleTransform(size / 512f, size / 512f);
        paint(g);
        return bmp;
    }

    private static void Tile(Graphics g, Color color, float margin, float radius)
    {
        using var path = RoundedRect(new RectangleF(margin, margin, 512 - 2 * margin, 512 - 2 * margin), radius);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    private static void Line(Graphics g, Color color, float width, params (float X, float Y)[] points)
    {
        using var pen = new Pen(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLines(pen, points.Select(p => new PointF(p.X, p.Y)).ToArray());
    }

    private static void Dot(Graphics g, Color color, float x, float y, float r)
    {
        using var brush = new SolidBrush(color);
        g.FillEllipse(brush, x - r, y - r, 2 * r, 2 * r);
    }

    /// <summary>Creates an Icon (owning its handle copy) from a bitmap.</summary>
    public static Icon ToIcon(Bitmap bmp)
    {
        var h = bmp.GetHicon();
        try { return (Icon)Icon.FromHandle(h).Clone(); }
        finally { DestroyIcon(h); }
    }

    /// <summary>Writes a multi-resolution .ico with PNG-compressed entries (supported since Windows Vista).</summary>
    public static void WriteIco(string path, IEnumerable<Bitmap> images)
    {
        var pngs = images.Select(b => (b.Width, Png: ToPng(b))).ToList();
        using var fs = File.Create(path);
        using var w = new BinaryWriter(fs);
        w.Write((short)0); w.Write((short)1); w.Write((short)pngs.Count);
        var offset = 6 + 16 * pngs.Count;
        foreach (var (size, png) in pngs)
        {
            w.Write((byte)(size >= 256 ? 0 : size)); w.Write((byte)(size >= 256 ? 0 : size));
            w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
            w.Write(png.Length); w.Write(offset);
            offset += png.Length;
        }
        foreach (var (_, png) in pngs) w.Write(png);
    }

    /// <summary>Generates app.ico and icon.png (committed under assets) and the tray icons for review (run: Mihenk.exe --generate-icons &lt;dir&gt;).</summary>
    public static void GenerateAssets(string dir)
    {
        Directory.CreateDirectory(dir);
        int[] appSizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
        WriteIco(Path.Combine(dir, "app.ico"), appSizes.Select(DrawApp));
        using (var big = DrawApp(512)) big.Save(Path.Combine(dir, "icon.png"), ImageFormat.Png);
        foreach (var glyph in Enum.GetValues<TrayGlyph>())
            WriteIco(Path.Combine(dir, $"tray-{glyph.ToString().ToLowerInvariant()}.ico"), new[] { 16, 20, 24, 32, 48 }.Select(sz => DrawTray(glyph, sz)));
    }

    private static byte[] ToPng(Bitmap b)
    {
        using var ms = new MemoryStream();
        b.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        var d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);
}
