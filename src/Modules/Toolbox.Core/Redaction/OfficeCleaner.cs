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
                if (!from.Entries.Any(e => Same(e, Types))) throw new InvalidDataException("This is not a Word, Excel or PowerPoint file.");
                // The file itself says where its properties are; the usual names are only a habit.
                var properties = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "docProps/core.xml", "docProps/app.xml", "docProps/custom.xml" };
                var pictures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var names = from.Entries.Select(EntryName).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var e in from.Entries.Where(e => Same(e, Relations)))
                    foreach (var r in Load(e).Elements().Where(r => (string?)r.Attribute("TargetMode") != "External"))
                    {
                        var type = (string?)r.Attribute("Type") ?? "";
                        var property = type.EndsWith("/core-properties", StringComparison.OrdinalIgnoreCase) || type.EndsWith("/extended-properties", StringComparison.OrdinalIgnoreCase) || type.EndsWith("/custom-properties", StringComparison.OrdinalIgnoreCase);
                        if (!property && !IsThumbnail(r)) continue;
                        var name = PartName(r.Attribute("Target"));
                        if (!names.Contains(name)) left.Add("unchecked"); // never call a file clean when its details were not found
                        (property ? properties : pictures).Add(name);
                    }

                foreach (var e in from.Entries)
                {
                    if (pictures.Contains(EntryName(e))) continue;
                    var copy = to.CreateEntry(e.FullName);
                    copy.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
                    using var output = copy.Open();
                    if (properties.Contains(EntryName(e)))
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
        var name = EntryName(e);
        bool Has(string part) => name.Contains(part, StringComparison.OrdinalIgnoreCase);
        if (Has("comment")) left.Add("comments");
        if (Has("/media/")) left.Add("pictures");
        if (Has("/embeddings/")) left.Add("embedded");
        if (Has("/people") || Has("/persons/")) left.Add("people");
        if (Has("/revisions/")) left.Add("changes");
        if (Has("thumbnail")) left.Add("preview");
        if (left.Contains("changes") || Has("comment") || !name.StartsWith("word/", StringComparison.OrdinalIgnoreCase) || !name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) return;
        // Changes can also be in headers, footers and notes.
        using var input = e.Open();
        using var reader = Reader(input);
        while (reader.Read())
            if (reader.NodeType == XmlNodeType.Element && (Changes.Contains(reader.LocalName) || reader.LocalName.EndsWith("PrChange", StringComparison.Ordinal))) { left.Add("changes"); return; }
    }

    private static bool Same(ZipArchiveEntry e, string name) => EntryName(e).Equals(name, StringComparison.OrdinalIgnoreCase);
    private static bool IsThumbnail(XElement r) => ((string?)r.Attribute("Type"))?.EndsWith("/thumbnail", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Written the same way as <see cref="PartName"/>, so that both can be compared.</summary>
    private static string EntryName(ZipArchiveEntry e) => Uri.UnescapeDataString(e.FullName.Replace('\\', '/')).TrimStart('/');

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
