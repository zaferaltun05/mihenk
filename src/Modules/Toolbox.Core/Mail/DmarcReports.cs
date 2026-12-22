using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace Toolbox.Core.Mail;

/// <summary>Everything one server sent in the name of the domain during the report period.</summary>
public sealed record DmarcSource(string Address, string Domain, long Messages, long Passed, long Stopped, IReadOnlyList<string> SpfDomains, IReadOnlyList<string> DkimDomains);

public sealed record DmarcSummary(IReadOnlyList<string> Reporters, DateTimeOffset? From, DateTimeOffset? To, long Messages, long Passed, IReadOnlyList<DmarcSource> Sources, IReadOnlyList<string> Unreadable);

/// <summary>Adds up the reports that mail services send as .xml, .xml.gz or .zip.</summary>
public static class DmarcReports
{
    private const int MaxBytes = 50 << 20;

    public static DmarcSummary Read(IEnumerable<string> files)
    {
        var bad = new List<string>();
        var reporters = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<(string Ip, string Domain, long Count, bool Pass, bool Stopped, string? Spf, string? Dkim)>();
        var seen = new HashSet<string>();
        DateTimeOffset? from = null, to = null;
        foreach (var file in files)
            try
            {
                foreach (var doc in Documents(file))
                {
                    XNamespace ns = doc.Root?.Name.Namespace ?? XNamespace.None;
                    string? V(XElement? e, params string[] path) { foreach (var p in path) e = e?.Element(ns + p); return e?.Value.Trim(); }
                    if (doc.Root is not { } root || root.Name.LocalName != "feedback") throw new InvalidDataException("not a DMARC report");
                    var by = V(root, "report_metadata", "org_name") ?? "?";
                    if (!seen.Add(by + "|" + V(root, "report_metadata", "report_id"))) continue; // the same report twice
                    reporters.Add(by);
                    if (Unix(V(root, "report_metadata", "date_range", "begin")) is { } b && (from is null || b < from)) from = b;
                    if (Unix(V(root, "report_metadata", "date_range", "end")) is { } e2 && (to is null || e2 > to)) to = e2;
                    foreach (var r in root.Elements(ns + "record"))
                    {
                        var row = r.Element(ns + "row");
                        var policy = row?.Element(ns + "policy_evaluated");
                        rows.Add((V(row, "source_ip") ?? "?", V(r, "identifiers", "header_from") ?? V(root, "policy_published", "domain") ?? "?", long.TryParse(V(row, "count"), out var n) ? n : 0,
                            V(policy, "spf") == "pass" || V(policy, "dkim") == "pass", V(policy, "disposition") is "quarantine" or "reject", V(r, "auth_results", "spf", "domain"), V(r, "auth_results", "dkim", "domain")));
                    }
                }
            }
            catch (Exception e) when (e is IOException or InvalidDataException or XmlException or UnauthorizedAccessException) { bad.Add(Path.GetFileName(file)); }

        var sources = rows.GroupBy(r => (r.Ip, r.Domain)).Select(g => new DmarcSource(g.Key.Ip, g.Key.Domain, g.Sum(r => r.Count), g.Where(r => r.Pass).Sum(r => r.Count), g.Where(r => r.Stopped).Sum(r => r.Count),
            [.. g.Select(r => r.Spf).OfType<string>().Distinct()], [.. g.Select(r => r.Dkim).OfType<string>().Distinct()]))
            .OrderByDescending(s => s.Messages - s.Passed).ThenByDescending(s => s.Messages).ToList();
        return new([.. reporters], from, to, rows.Sum(r => r.Count), rows.Where(r => r.Pass).Sum(r => r.Count), sources, bad);
    }

    private static IEnumerable<XDocument> Documents(string file)
    {
        using var stream = File.OpenRead(file);
        Span<byte> head = stackalloc byte[2];
        var got = stream.Read(head);
        stream.Position = 0;
        if (got == 2 && head[0] == 0x1F && head[1] == 0x8B) return [Load(new GZipStream(stream, CompressionMode.Decompress))];
        if (got == 2 && head[0] == 'P' && head[1] == 'K')
        {
            using var zip = new ZipArchive(stream);
            return zip.Entries.Where(e => e.Name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).Take(1000).Select(e => { using var s = e.Open(); return Load(s); }).ToList();
        }
        return [Load(stream)];
    }

    /// <summary>The files come from strangers: no document types, no outside references, and a limit after unpacking.</summary>
    private static XDocument Load(Stream stream)
    {
        using var copy = new MemoryStream();
        var buffer = new byte[81920];
        for (int n; (n = stream.Read(buffer)) > 0;) { if (copy.Length + n > MaxBytes) throw new InvalidDataException("too large"); copy.Write(buffer, 0, n); }
        copy.Position = 0;
        using var reader = XmlReader.Create(copy, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return XDocument.Load(reader);
    }

    private static DateTimeOffset? Unix(string? s) => long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n is > 0 and < 253402300799 ? DateTimeOffset.FromUnixTimeSeconds(n) : null;
}
