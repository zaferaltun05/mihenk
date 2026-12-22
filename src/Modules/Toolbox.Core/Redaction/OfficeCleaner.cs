using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Toolbox.Core.Redaction;

/// <param name="Removed">What the properties held, for example "Author: ...".</param>
/// <param name="Left">Codes of things that stay in the document and can still tell something.</param>
public sealed record CleanResult(IReadOnlyList<string> Removed, IReadOnlyList<string> Left);

/// <summary>Writes a copy of a Word, Excel or PowerPoint file without its document properties and preview picture. The content stays as it is.</summary>
public static class OfficeCleaner
{
    private const string Relations = "_rels/.rels", Types = "[Content_Types].xml";
    private static readonly HashSet<string> Changes = ["ins", "del", "moveFrom", "moveTo", "cellIns", "cellDel", "cellMerge"];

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
                if (from.GetEntry(Types) is null) throw new InvalidDataException("This is not a Word, Excel or PowerPoint file.");
                // The file itself says where its properties are; the usual names are only a habit.
                var properties = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "docProps/core.xml", "docProps/app.xml", "docProps/custom.xml" };
                var pictures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var e in from.Entries.Where(e => Same(e, Relations)))
                    foreach (var r in Load(e).Elements().Where(r => (string?)r.Attribute("TargetMode") != "External"))
                    {
                        var type = (string?)r.Attribute("Type") ?? "";
                        if (type.EndsWith("/core-properties", StringComparison.OrdinalIgnoreCase) || type.EndsWith("/extended-properties", StringComparison.OrdinalIgnoreCase) || type.EndsWith("/custom-properties", StringComparison.OrdinalIgnoreCase)) properties.Add(PartName(r.Attribute("Target")));
                        else if (IsThumbnail(r)) pictures.Add(PartName(r.Attribute("Target")));
                    }

                foreach (var e in from.Entries)
                {
                    if (pictures.Contains(e.FullName)) continue;
                    var copy = to.CreateEntry(e.FullName);
                    copy.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
                    using var output = copy.Open();
                    if (properties.Contains(e.FullName))
                    {
                        // Emptied, not left out: other parts of the file point to these.
                        var root = Load(e);
                        removed.AddRange(root.Elements().Where(x => x.Name.LocalName is not ("TitlesOfParts" or "HeadingPairs") && x.Value.Trim().Length > 0).Select(x => $"{x.Attribute("name")?.Value ?? x.Name.LocalName}: {x.Value.Trim()}"));
                        root.RemoveNodes();
                        Save(root, output);
                        continue;
                    }
                    if (pictures.Count > 0 && (Same(e, Relations) || Same(e, Types)))
                    {
                        var root = Load(e);
                        root.Elements().Where(x => IsThumbnail(x) || x.Attribute("PartName") is { } name && pictures.Contains(PartName(name))).Remove();
                        Save(root, output);
                        continue;
                    }
                    Remaining(e, left);
                    using var input = e.Open();
                    input.CopyTo(output);
                }
            }
            File.Move(temp, target, true);
        }
        finally { File.Delete(temp); }
        return new(removed, [.. left]);
    }

    private static void Remaining(ZipArchiveEntry e, SortedSet<string> left)
    {
        bool Has(string part) => e.FullName.Contains(part, StringComparison.OrdinalIgnoreCase);
        if (Has("comment")) left.Add("comments");
        if (Has("/media/")) left.Add("pictures");
        if (Has("/embeddings/")) left.Add("embedded");
        if (Has("/people") || Has("/persons/")) left.Add("people");
        if (Has("/revisions/")) left.Add("changes");
        if (Has("thumbnail")) left.Add("preview");
        if (left.Contains("changes") || Has("comment") || !e.FullName.StartsWith("word/", StringComparison.OrdinalIgnoreCase) || !e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) return;
        // Changes can also be in headers, footers and notes.
        using var input = e.Open();
        using var reader = Reader(input);
        while (reader.Read())
            if (reader.NodeType == XmlNodeType.Element && (Changes.Contains(reader.LocalName) || reader.LocalName.EndsWith("PrChange", StringComparison.Ordinal))) { left.Add("changes"); return; }
    }

    private static bool Same(ZipArchiveEntry e, string name) => e.FullName.Equals(name, StringComparison.OrdinalIgnoreCase);
    private static bool IsThumbnail(XElement r) => ((string?)r.Attribute("Type"))?.EndsWith("/thumbnail", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>"/docProps/core.xml", "docProps/core.xml" and "./docProps/core.xml" all name the same part.</summary>
    private static string PartName(XAttribute? target) => Uri.UnescapeDataString(new Uri(new Uri("http://x/"), target?.Value ?? "").AbsolutePath).TrimStart('/');

    private static XmlReader Reader(Stream input) => XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });

    private static XElement Load(ZipArchiveEntry e)
    {
        using var input = e.Open();
        using var reader = Reader(input);
        return XDocument.Load(reader).Root!;
    }

    private static void Save(XElement root, Stream output)
    {
        using var writer = new StreamWriter(output, new UTF8Encoding(false));
        new XDocument(root).Save(writer);
    }
}
