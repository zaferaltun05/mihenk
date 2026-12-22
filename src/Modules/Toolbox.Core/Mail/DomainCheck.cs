using System.Globalization;

namespace Toolbox.Core.Mail;

/// <param name="SpfLookups">Receivers stop after 10 and treat the record as broken.</param>
/// <param name="Problems">Codes; the interface has the words.</param>
public sealed record DomainReport(string Domain, bool ReceivesMail, string? Spf, int SpfLookups, string? Dmarc, string? Policy, string? Selector, string? Dkim, IReadOnlyList<string> Problems);

/// <summary>Reads what a domain publishes about who may send mail in its name.</summary>
public static class DomainCheck
{
    /// <summary>Null when the text is not a domain name.</summary>
    public static string? Normalize(string text)
    {
        text = text.Trim().TrimEnd('.');
        if (text.Contains('@')) text = text[(text.LastIndexOf('@') + 1)..];
        if (Uri.TryCreate(text, UriKind.Absolute, out var u) && u.Host.Length > 0) text = u.Host;
        try { text = new IdnMapping().GetAscii(text).ToLowerInvariant(); } catch (ArgumentException) { return null; }
        return text.Contains('.') && text.Length < 254 && Uri.CheckHostName(text) == UriHostNameType.Dns ? text : null;
    }

    public static DomainReport Run(string domain, string? selector, ITextLookup dns)
    {
        var problems = new List<string>();
        var spf = dns.Text(domain).Where(t => IsSpf(t)).ToList();
        var lookups = 0;
        if (spf.Count == 0) problems.Add("spfMissing");
        else
        {
            if (spf.Count > 1) problems.Add("spfTwice");
            lookups = Count(spf[0], domain, dns, []);
            if (lookups > 10) problems.Add("spfTooMany");
            if (spf[0].Split(' ').Any(t => t is "+all" or "all")) problems.Add("spfOpen");
        }

        // A subdomain without its own record uses the one of the domain above it.
        string? dmarc = null;
        for (var d = domain; dmarc is null && d.Contains('.'); d = d[(d.IndexOf('.') + 1)..]) dmarc = dns.Text("_dmarc." + d).FirstOrDefault(t => t.StartsWith("v=DMARC1", StringComparison.OrdinalIgnoreCase));
        var policy = dmarc?.Split(';').Select(t => t.Trim()).FirstOrDefault(t => t.StartsWith("p=", StringComparison.OrdinalIgnoreCase))?[2..].Trim().ToLowerInvariant();
        if (dmarc is null) problems.Add("dmarcMissing");
        else if (policy is not ("none" or "quarantine" or "reject")) problems.Add("dmarcBroken");
        else if (policy == "none") problems.Add("dmarcWatching");

        string? dkim = null;
        if (selector is { Length: > 0 })
        {
            dkim = dns.Text($"{selector}._domainkey.{domain}").FirstOrDefault(t => t.Contains("p=", StringComparison.Ordinal));
            if (dkim is null) problems.Add("dkimMissing");
            else if (dkim.Split(';').Any(t => t.Trim() == "p=")) problems.Add("dkimRevoked");
        }
        return new(domain, dns.HasMail(domain), spf.FirstOrDefault(), lookups, dmarc, policy, selector is { Length: > 0 } ? selector : null, dkim, problems);
    }

    private static bool IsSpf(string t) => t.Equals("v=spf1", StringComparison.OrdinalIgnoreCase) || t.StartsWith("v=spf1 ", StringComparison.OrdinalIgnoreCase);

    /// <summary>Counts the terms that make a receiver ask DNS again, following includes and redirects.</summary>
    private static int Count(string record, string domain, ITextLookup dns, HashSet<string> seen)
    {
        var total = 0;
        foreach (var raw in record.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1))
        {
            var term = raw.TrimStart('+', '-', '~', '?').ToLowerInvariant();
            var name = term.Split(':', '/', '=')[0];
            if (name is not ("include" or "a" or "mx" or "ptr" or "exists" or "redirect")) continue;
            total++;
            if (total > 30) return total;
            if (name is not ("include" or "redirect")) continue;
            var next = term[(name.Length + 1)..];
            if (next.Length == 0 || next.Contains('%') || !seen.Add(next)) continue;
            if (dns.Text(next).FirstOrDefault(IsSpf) is { } inner) total += Count(inner, next, dns, seen);
        }
        return total;
    }
}
