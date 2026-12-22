using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Toolbox.Core.Redaction;

/// <summary>A rectangle in parts of the picture: 0 is the left or top edge, 1 the right or bottom one.</summary>
public sealed record Box(double X, double Y, double W, double H);

public static class Pictures
{
    /// <summary>Paints solid black. Blurred or pixelated text can be worked out again; black cannot.</summary>
    public static void Cover(Bitmap picture, IEnumerable<Box> boxes)
    {
        using var g = Graphics.FromImage(picture);
        g.SmoothingMode = SmoothingMode.None;
        foreach (var b in boxes)
        {
            int left = (int)Math.Floor(Math.Clamp(b.X, 0, 1) * picture.Width), top = (int)Math.Floor(Math.Clamp(b.Y, 0, 1) * picture.Height);
            int right = (int)Math.Ceiling(Math.Clamp(b.X + b.W, 0, 1) * picture.Width), bottom = (int)Math.Ceiling(Math.Clamp(b.Y + b.H, 0, 1) * picture.Height);
            if (right > left && bottom > top) g.FillRectangle(Brushes.Black, left, top, right - left, bottom - top);
        }
    }

    /// <summary>A plain copy: no camera data, no colour profile, no thumbnail, turned the way it is shown.</summary>
    public static Bitmap Plain(Image source)
    {
        const int Orientation = 0x0112;
        if (source.PropertyIdList.Contains(Orientation) && source.GetPropertyItem(Orientation)?.Value is [var o, ..])
            source.RotateFlip(o switch { 2 => RotateFlipType.RotateNoneFlipX, 3 => RotateFlipType.Rotate180FlipNone, 4 => RotateFlipType.Rotate180FlipX, 5 => RotateFlipType.Rotate90FlipX, 6 => RotateFlipType.Rotate90FlipNone, 7 => RotateFlipType.Rotate270FlipX, 8 => RotateFlipType.Rotate270FlipNone, _ => RotateFlipType.RotateNoneFlipNone });
        var copy = new Bitmap(source.Width, source.Height, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(copy);
        g.Clear(Color.White);
        g.DrawImage(source, new Rectangle(0, 0, copy.Width, copy.Height));
        return copy;
    }

    public static byte[] Jpeg(Image picture, long quality)
    {
        using var to = new MemoryStream();
        using var options = new EncoderParameters(1);
        options.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
        picture.Save(to, ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid), options);
        return to.ToArray();
    }

    public static byte[] Png(Image picture) { using var to = new MemoryStream(); picture.Save(to, ImageFormat.Png); return to.ToArray(); }
}
