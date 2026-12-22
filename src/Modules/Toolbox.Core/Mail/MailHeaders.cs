using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Toolbox.Core.Mail;

public sealed record Header(string Name, string Value);

/// <param name="DelaySeconds">Time since the previous server; null when a date is missing.</param>
public sealed record Hop(string? From, string? By, string? Address, string? Protocol, DateTimeOffset? Time, double? DelaySeconds);

/// <summary>Reads the header block of a message as it was received, without contacting anyone.</summary>
public static partial class MailHeaders
{
    public const int MaxChars = 2_000_000;

    public static IReadOnlyList<Header> Parse(string text)
    {
        if (text.Length > MaxChars) text = text[..MaxChars];
        var list = new List<Header>();
        foreach (var line in text.TrimStart('\uFEFF', '\r', '\n', ' ').Split('\n').Select(l => l.TrimEnd('\r')))
        {
            if (line.Length == 0) { if (list.Count > 0) break; continue; }
            if (line[0] is ' ' or '\t') { if (list.Count > 0) list[^1] = list[^1] with { Value = list[^1].Value + " " + line.Trim() }; continue; }
            var colon = line.IndexOf(':');
            if (colon > 0 && !line.AsSpan(0, colon).ContainsAny(' ', '\t')) list.Add(new(line[..colon], line[(colon + 1)..].Trim()));
        }
        return list;
    }

    public static string? First(this IReadOnlyList<Header> headers, string name) => headers.FirstOrDefault(h => h.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;
    public static IEnumerable<string> All(this IReadOnlyList<Header> headers, string name) => headers.Where(h => h.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(h => h.Value);

    /// <summary>"=?utf-8?B?...?=" and "=?utf-8?Q?...?=" as readable text.</summary>
    public static string Decode(string? value) => value is null ? "" : EncodedWord().Replace(BetweenWords().Replace(value, "$1"), m =>
    {
        try
        {
            var encoding = CodePagesEncodingProvider.Instance.GetEncoding(m.Groups[1].Value) ?? Encoding.GetEncoding(m.Groups[1].Value);
            var body = m.Groups[3].Value;
            if (m.Groups[2].Value is "B" or "b") return encoding.GetString(Convert.FromBase64String(body));
            var raw = new List<byte>();
            for (var i = 0; i < body.Length; i++)
            {
                if (body[i] == '=' && i + 2 < body.Length && byte.TryParse(body.AsSpan(i + 1, 2), NumberStyles.HexNumber, null, out var b)) { raw.Add(b); i += 2; }
                else raw.Add(body[i] == '_' ? (byte)' ' : (byte)body[i]);
            }
            return encoding.GetString([.. raw]);
        }
        catch (Exception e) when (e is ArgumentException or FormatException) { return m.Value; }
    });

    /// <summary>Splits "Name &lt;user@example.com&gt;". The address is taken from the last angle bracket, as mail servers do.</summary>
    public static (string Name, string Address) Mailbox(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return ("", "");
        int open = value.LastIndexOf('<'), close = value.LastIndexOf('>');
        if (open >= 0 && close > open) return (Decode(value[..open].Trim().Trim('"')).Trim(), value[(open + 1)..close].Trim());
        return ("", AddressPattern().Match(value) is { Success: true } m ? m.Value : "");
    }

    public static string DomainOf(string address) => address.LastIndexOf('@') is var at and >= 0 ? address[(at + 1)..].Trim().TrimEnd('.').ToLowerInvariant() : "";

    /// <summary>Received lines, oldest first. Each server adds its own at the top.</summary>
    public static IReadOnlyList<Hop> Hops(IReadOnlyList<Header> headers)
    {
        var hops = new List<Hop>();
        DateTimeOffset? before = null;
        foreach (var value in headers.All("Received").Reverse())
        {
            var semicolon = value.LastIndexOf(';');
            var time = semicolon >= 0 ? Date(value[(semicolon + 1)..]) : null;
            var body = semicolon >= 0 ? value[..semicolon] : value;
            string? Part(string word) => Regex.Match(body, $@"(?:^|\s){word}\s+([^\s;()]+)", RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups[1].Value : null;
            var address = Bracketed().Matches(body).Select(m => m.Groups[1].Value).FirstOrDefault(a => IPAddress.TryParse(a, out _));
            hops.Add(new(Part("from"), Part("by"), address, Part("with"), time, time is { } t && before is { } b ? (t - b).TotalSeconds : null));
            before = time ?? before;
        }
        return hops;
    }

    public static DateTimeOffset? Date(string? value)
    {
        if (value is null) return null;
        value = Comment().Replace(value, "").Trim();
        value = NamedZone().Replace(value, "+0000");
        return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : null;
    }

    [GeneratedRegex(@"=\?([\w-]+)(?:\*[\w-]+)?\?([BbQq])\?([^?]*)\?=")] private static partial Regex EncodedWord();
    [GeneratedRegex(@"(\?=)\s+(?==\?)")] private static partial Regex BetweenWords();
    [GeneratedRegex(@"[^\s<>,;""]+@[^\s<>,;""]+")] private static partial Regex AddressPattern();
    [GeneratedRegex(@"\[(?:IPv6:)?([0-9A-Fa-f:.]+)\]", RegexOptions.IgnoreCase)] private static partial Regex Bracketed();
    [GeneratedRegex(@"\([^)]*\)")] private static partial Regex Comment();
    [GeneratedRegex(@"\b(?:GMT|UTC|UT)\b")] private static partial Regex NamedZone();
}
