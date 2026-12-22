using System.Drawing;
using System.Text;
using System.Text.RegularExpressions;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace Toolbox.Core.Redaction;

/// <param name="Kind">"email", "iban", "card", "id" or "phone".</param>
public sealed record Finding(string Kind, string Text, Box Box);

internal sealed record Word(string Text, double X, double Y, double W, double H);

/// <summary>
/// Looks for personal data with the text recognition that is part of Windows; nothing leaves the computer.
/// Recognition misreads characters, so these are suggestions. Numbers are not checked for a valid check digit
/// for the same reason: one misread digit would hide a real number.
/// </summary>
public static partial class PersonalData
{
    public static bool Available => OcrEngine.TryCreateFromUserProfileLanguages() is not null;

    public static async Task<IReadOnlyList<Finding>> FindAsync(Bitmap page)
    {
        var engine = OcrEngine.TryCreateFromUserProfileLanguages() ?? throw new NotSupportedException("Windows has no text recognition for your language.");
        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream.GetOutputStreamAt(0))) { writer.WriteBytes(Pictures.Png(page)); await writer.StoreAsync(); }
        var decoder = await BitmapDecoder.CreateAsync(stream);
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        var result = await engine.RecognizeAsync(bitmap);
        return [.. result.Lines.SelectMany(l => Match([.. l.Words.Select(w => new Word(w.Text, w.BoundingRect.X / page.Width, w.BoundingRect.Y / page.Height, w.BoundingRect.Width / page.Width, w.BoundingRect.Height / page.Height))]))];
    }

    internal static IEnumerable<Finding> Match(IReadOnlyList<Word> line)
    {
        var text = new StringBuilder();
        var starts = new List<int>();
        foreach (var w in line) { if (text.Length > 0) text.Append(' '); starts.Add(text.Length); text.Append(w.Text); }
        var taken = new List<(int From, int To)>();
        foreach (var (kind, pattern) in new[] { ("email", Email()), ("iban", Iban()), ("card", Card()), ("id", Id()), ("phone", Phone()) })
            foreach (Match m in pattern.Matches(kind == "email" ? text.ToString() : Digits(text.ToString())))
            {
                int from = m.Index, to = m.Index + m.Length;
                if (taken.Any(t => from < t.To && t.From < to)) continue;
                taken.Add((from, to));
                var hit = line.Where((w, i) => starts[i] < to && starts[i] + w.Text.Length > from).ToList();
                double x = hit.Min(w => w.X), y = hit.Min(w => w.Y), right = hit.Max(w => w.X + w.W), bottom = hit.Max(w => w.Y + w.H), edge = (bottom - y) * .15;
                yield return new(kind, text.ToString(from, to - from), new(x - edge, y - edge, right - x + 2 * edge, bottom - y + 2 * edge));
            }
    }

    /// <summary>Recognition often reads 0 as O and 1 as l. In a word made only of digits and these letters they are put back; the length stays the same.</summary>
    private static string Digits(string text) => Numeric().Replace(text, m => m.Value.Any(char.IsAsciiDigit) || m.Value.Length == 2 ? m.Value.Replace('O', '0').Replace('o', '0').Replace('l', '1').Replace('I', '1') : m.Value);

    [GeneratedRegex(@"(?<![^\s+(-])[\dOolI]{2,}(?![^\s).,;-])")] private static partial Regex Numeric();
    // A space may appear around @ and dots when letters stand far apart.
    [GeneratedRegex(@"[\w.+-]+ ?@ ?[\w-]+(?: ?\. ?[\w-]{2,})+")] private static partial Regex Email();
    [GeneratedRegex(@"\b[A-Z]{2} ?\d{2}(?: ?[A-Z0-9]{4}){3,7}(?: ?[A-Z0-9]{1,3})?\b")] private static partial Regex Iban();
    [GeneratedRegex(@"\b\d{4}[ -]?\d{4}[ -]?\d{4}[ -]?\d{4}\b")] private static partial Regex Card();
    [GeneratedRegex(@"(?<![\d+])[1-9]\d{10}(?!\d)")] private static partial Regex Id();
    [GeneratedRegex(@"(?<!\d)(?:\+\d{1,3}[ .-]?|0)?\(?\d{3}\)?[ .-]?\d{3}[ .-]?\d{2}[ .-]?\d{2}(?!\d)")] private static partial Regex Phone();
}
