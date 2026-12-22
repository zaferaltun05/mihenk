using System.Drawing;
using System.Globalization;
using System.Text;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace Toolbox.Core.Redaction;

/// <summary>
/// A PDF or picture opened for covering parts of it. The saved copy is built from pictures of the pages only, so text,
/// attachments, form fields, earlier versions and document properties of the original cannot be in it.
/// </summary>
public sealed class PictureDocument : IDisposable
{
    private const double SaveDpi = 200;
    private readonly PdfDocument? _pdf;
    private readonly Bitmap? _picture;

    private PictureDocument(string path, PdfDocument? pdf, Bitmap? picture) { Path = path; _pdf = pdf; _picture = picture; }

    public string Path { get; }
    public bool IsPdf => _pdf is not null;
    public int Pages => (int?)_pdf?.PageCount ?? 1;

    public static async Task<PictureDocument> OpenAsync(string path)
    {
        var bytes = await File.ReadAllBytesAsync(path).ConfigureAwait(false);
        if (bytes.AsSpan(0, Math.Min(1024, bytes.Length)).IndexOf("%PDF-"u8) < 0)
        {
            using var from = new MemoryStream(bytes);
            using var image = Image.FromStream(from);
            return new(path, null, Pictures.Plain(image));
        }
        using var memory = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(memory.GetOutputStreamAt(0))) { writer.WriteBytes(bytes); await writer.StoreAsync(); }
        return new(path, await PdfDocument.LoadFromStreamAsync(memory), null);
    }

    /// <summary>One page as a picture, at most <paramref name="longest"/> pixels on its longer side.</summary>
    public async Task<Bitmap> PageAsync(int index, int longest)
    {
        if (_picture is not null)
        {
            var scale = Math.Min(1.0, (double)longest / Math.Max(_picture.Width, _picture.Height));
            lock (_picture) return new Bitmap(_picture, Math.Max(1, (int)(_picture.Width * scale)), Math.Max(1, (int)(_picture.Height * scale)));
        }
        using var page = _pdf!.GetPage((uint)index);
        var size = page.Size;
        var factor = Math.Min(SaveDpi / 96, longest / Math.Max(size.Width, size.Height));
        using var stream = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(stream, new PdfPageRenderOptions { DestinationWidth = (uint)Math.Max(1, size.Width * factor), DestinationHeight = (uint)Math.Max(1, size.Height * factor) });
        using var image = Image.FromStream(stream.AsStreamForRead());
        return Pictures.Plain(image);
    }

    /// <summary>Writes the covered copy. The original is never written to.</summary>
    public async Task SaveAsync(string path, IReadOnlyDictionary<int, IReadOnlyList<Box>> boxes, Action<int> progress, CancellationToken cancel)
    {
        if (System.IO.Path.GetFullPath(path).Equals(System.IO.Path.GetFullPath(Path), StringComparison.OrdinalIgnoreCase)) throw new IOException("Choose another name; the original is kept.");
        IReadOnlyList<Box> On(int page) => boxes.GetValueOrDefault(page) ?? [];
        var temp = path + ".new";
        try
        {
            if (_picture is not null && !path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                using var copy = await PageAsync(0, int.MaxValue).ConfigureAwait(false);
                Pictures.Cover(copy, On(0));
                await File.WriteAllBytesAsync(temp, path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? Pictures.Png(copy) : Pictures.Jpeg(copy, 92), cancel).ConfigureAwait(false);
            }
            else
            {
                using var file = File.Create(temp);
                var pdf = new PicturePdf(file, Pages);
                for (var i = 0; i < Pages; i++)
                {
                    cancel.ThrowIfCancellationRequested();
                    using var picture = await PageAsync(i, 6000).ConfigureAwait(false);
                    Pictures.Cover(picture, On(i));
                    var (w, h) = _picture is not null ? (picture.Width * 0.75, picture.Height * 0.75) : Points(i);
                    pdf.Add(Pictures.Jpeg(picture, 88), picture.Width, picture.Height, w, h);
                    progress(i + 1);
                }
                pdf.End();
            }
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    private (double W, double H) Points(int index) { using var page = _pdf!.GetPage((uint)index); return (page.Size.Width * 0.75, page.Size.Height * 0.75); }

    public void Dispose() => _picture?.Dispose();
}

/// <summary>Writes a PDF that holds one JPEG per page and nothing else.</summary>
internal sealed class PicturePdf
{
    private readonly Stream _to;
    private readonly List<long> _at = [];
    private readonly int _pages;
    private long _position;

    public PicturePdf(Stream to, int pages)
    {
        (_to, _pages) = (to, pages);
        Write("%PDF-1.4\n%\u00e2\u00e3\u00cf\u00d3\n");
        Object("<< /Type /Catalog /Pages 2 0 R >>");
        Object($"<< /Type /Pages /Count {pages} /Kids [{string.Join(' ', Enumerable.Range(0, pages).Select(i => $"{3 + i * 3} 0 R"))}] >>");
    }

    public void Add(byte[] jpeg, int width, int height, double w, double h)
    {
        var id = _at.Count + 1;
        string W = w.ToString("0.##", CultureInfo.InvariantCulture), H = h.ToString("0.##", CultureInfo.InvariantCulture), draw = $"q {W} 0 0 {H} 0 0 cm /P Do Q";
        Object($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {W} {H}] /Resources << /XObject << /P {id + 2} 0 R >> >> /Contents {id + 1} 0 R >>");
        Object($"<< /Length {draw.Length} >>\nstream\n{draw}\nendstream");
        Start(); Write($"<< /Type /XObject /Subtype /Image /Width {width} /Height {height} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {jpeg.Length} >>\nstream\n");
        _to.Write(jpeg); _position += jpeg.Length;
        Write("\nendstream\nendobj\n");
    }

    public void End()
    {
        if (_at.Count != 2 + _pages * 3) throw new InvalidOperationException("Pages are missing.");
        var table = _position;
        Write($"xref\n0 {_at.Count + 1}\n0000000000 65535 f \n{string.Concat(_at.Select(a => $"{a:0000000000} 00000 n \n"))}trailer\n<< /Size {_at.Count + 1} /Root 1 0 R >>\nstartxref\n{table}\n%%EOF\n");
    }

    private void Object(string body) { Start(); Write(body + "\nendobj\n"); }
    private void Start() { _at.Add(_position); Write($"{_at.Count} 0 obj\n"); }
    private void Write(string s) { var b = Encoding.Latin1.GetBytes(s); _to.Write(b); _position += b.Length; }
}
