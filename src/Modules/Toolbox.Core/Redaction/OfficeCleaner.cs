using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Toolbox.Core.Redaction;

/// <param name="Removed">What the properties held, for example "Author: ...".</param>
/// <param name="Left">Codes of things that stay in the document and can still tell something.</param>
public sealed record CleanResult(IReadOnlyList<string> Removed, IReadOnlyList<string> Left);

/// <summary>Writes a copy of a Word, Excel or PowerPoint file without its document properties. The content stays as it is.</summary>
public static class OfficeCleaner
{
    public static CleanResult Clean(string source, string target)
    {
        if (Path.GetFullPath(source).Equals(Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)) throw new IOException("Choose another name; the original is kept.");
        var removed = new List<string>();
        var left = new SortedSet<string>();
        var temp = target + ".new";
        try
        {
            using (var from = ZipFile.OpenRead(source))
            using (var to = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                if (from.GetEntry("[Content_Types].xml") is null) throw new InvalidDataException("This is not a Word, Excel or PowerPoint file.");
                foreach (var e in from.Entries)
                {
                    var copy = to.CreateEntry(e.FullName);
                    copy.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
                    using var output = copy.Open();
                    using var input = e.Open();
                    if (e.FullName is "docProps/core.xml" or "docProps/app.xml" or "docProps/custom.xml")
                    {
                        // Emptied, not left out: other parts of the file point to these.
                        using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                        var root = XDocument.Load(reader).Root!;
                        removed.AddRange(root.Elements().Where(x => x.Name.LocalName is not ("TitlesOfParts" or "HeadingPairs") && x.Value.Trim().Length > 0).Select(x => $"{x.Attribute("name")?.Value ?? x.Name.LocalName}: {x.Value.Trim()}"));
                        root.RemoveNodes();
                        using var writer = new StreamWriter(output, new UTF8Encoding(false));
                        new XDocument(root).Save(writer);
                        continue;
                    }
                    if (e.FullName.Contains("comments", StringComparison.OrdinalIgnoreCase)) left.Add("comments");
                    if (e.FullName.Contains("/media/", StringComparison.OrdinalIgnoreCase)) left.Add("pictures");
                    if (e.FullName.Contains("/embeddings/", StringComparison.OrdinalIgnoreCase)) left.Add("embedded");
                    if (e.FullName == "word/document.xml")
                    {
                        using var text = new StreamReader(input, Encoding.UTF8);
                        var body = text.ReadToEnd();
                        if (body.Contains("<w:ins ", StringComparison.Ordinal) || body.Contains("<w:del ", StringComparison.Ordinal)) left.Add("changes");
                        using var writer = new StreamWriter(output, new UTF8Encoding(false));
                        writer.Write(body);
                    }
                    else input.CopyTo(output);
                }
            }
            File.Move(temp, target, true);
        }
        finally { File.Delete(temp); }
        return new(removed, [.. left]);
    }
}
