using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Mihenk.App;

public enum TrayGlyph { Online, Degraded, Down, Paused, Unknown }

/// <summary>
/// Draws the app and tray icons from vector shapes so they are crisp at every DPI.
/// Tray states differ by colour AND shape (check, triangle, cross, bars, question mark).
/// </summary>
internal static class IconRenderer
{
    private static readonly Color Brand = Color.FromArgb(0x1E, 0x40, 0xAF);
    private static readonly Color BrandLight = Color.FromArgb(0x3B, 0x82, 0xF6);

    public static Bitmap DrawApp(int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        float s = size;
        var r = s * 0.22f;
        using (var path = RoundedRect(new RectangleF(s * 0.03f, s * 0.03f, s * 0.94f, s * 0.94f), r))
        using (var brush = new LinearGradientBrush(new PointF(0, 0), new PointF(s, s), BrandLight, Brand))
            g.FillPath(brush, path);

        // A pulse trace: flat – spike – dip – flat, the "evidence" line.
        using var pen = new Pen(Color.White, Math.Max(1.4f, s * 0.085f)) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLines(pen,
        [
            new PointF(s * 0.16f, s * 0.56f), new PointF(s * 0.36f, s * 0.56f), new PointF(s * 0.46f, s * 0.26f),
            new PointF(s * 0.58f, s * 0.76f), new PointF(s * 0.67f, s * 0.48f), new PointF(s * 0.84f, s * 0.48f),
        ]);
        return bmp;
    }

    public static Bitmap DrawTray(TrayGlyph glyph, int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = size;
        var fill = glyph switch
        {
            TrayGlyph.Online => Color.FromArgb(0x16, 0xA3, 0x4A),
            TrayGlyph.Degraded => Color.FromArgb(0xEA, 0xB3, 0x08),
            TrayGlyph.Down => Color.FromArgb(0xDC, 0x26, 0x26),
            _ => Color.FromArgb(0x64, 0x74, 0x8B),
        };
        using var white = new Pen(Color.White, Math.Max(1.5f, s * 0.13f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var brush = new SolidBrush(fill);
        using var outline = new Pen(Color.FromArgb(160, 0, 0, 0), Math.Max(1f, s / 24f));

        if (glyph == TrayGlyph.Degraded)
        {
            PointF[] tri = [new(s * 0.5f, s * 0.05f), new(s * 0.97f, s * 0.92f), new(s * 0.03f, s * 0.92f)];
            g.FillPolygon(brush, tri);
            g.DrawPolygon(outline, tri);
            using var dark = new Pen(Color.FromArgb(0x1F, 0x1F, 0x1F), Math.Max(1.5f, s * 0.12f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(dark, s * 0.5f, s * 0.36f, s * 0.5f, s * 0.6f);
            g.FillEllipse(new SolidBrush(dark.Color), s * 0.5f - s * 0.07f, s * 0.7f, s * 0.14f, s * 0.14f);
            return bmp;
        }

        var circle = new RectangleF(s * 0.04f, s * 0.04f, s * 0.92f, s * 0.92f);
        g.FillEllipse(brush, circle);
        g.DrawEllipse(outline, circle);
        switch (glyph)
        {
            case TrayGlyph.Online:
                g.DrawLines(white, [new PointF(s * 0.28f, s * 0.52f), new PointF(s * 0.44f, s * 0.68f), new PointF(s * 0.73f, s * 0.35f)]);
                break;
            case TrayGlyph.Down:
                g.DrawLine(white, s * 0.32f, s * 0.32f, s * 0.68f, s * 0.68f);
                g.DrawLine(white, s * 0.68f, s * 0.32f, s * 0.32f, s * 0.68f);
                break;
            case TrayGlyph.Paused:
                g.DrawLine(white, s * 0.39f, s * 0.3f, s * 0.39f, s * 0.7f);
                g.DrawLine(white, s * 0.61f, s * 0.3f, s * 0.61f, s * 0.7f);
                break;
            case TrayGlyph.Unknown:
                using (var f = new Font("Segoe UI", s * 0.55f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString("?", f, Brushes.White, new RectangleF(0, s * 0.02f, s, s), sf);
                break;
        }
        return bmp;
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

    /// <summary>Generates the icon files committed under assets/icons (run: InternetEvidence.exe --generate-icons &lt;dir&gt;).</summary>
    public static void GenerateAssets(string dir)
    {
        Directory.CreateDirectory(dir);
        int[] appSizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
        WriteIco(Path.Combine(dir, "app.ico"), appSizes.Select(DrawApp));
        using (var big = DrawApp(512)) big.Save(Path.Combine(dir, "app-512.png"), ImageFormat.Png);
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
