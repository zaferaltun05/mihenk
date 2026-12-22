using System.Text.RegularExpressions;

namespace Toolbox.Core.Mail;

public enum MailVerdict { Verified, Failed, Unknown }

/// <param name="Domain">The domain the result is about: envelope sender for SPF, signer for DKIM, From for DMARC.</param>
public sealed record AuthResult(string Method, string Result, string? Domain);

/// <summary>Things that are often seen in fake messages. Codes; the interface has the words.</summary>
public sealed record MailWarning(string Code, string Value);

public sealed record MailReport(string Subject, string FromName, string FromAddress, string FromDomain, string To, DateTimeOffset? Date, string? ReplyTo, string? ReturnPath, string? MessageId,
    MailVerdict Verdict, string? CheckedBy, IReadOnlyList<AuthResult> Results, IReadOnlyList<MailWarning> Warnings, string? SpamSign, IReadOnlyList<Hop> Hops, string? DkimSelector, string? DkimDomain);

/// <summary>
/// Explains what the receiving server found out about the sender. Nothing is verified again: a copied header can be
/// edited, so the result is only as good as the place it was copied from.
/// </summary>
public static partial class MailAnalyzer
{
    public static MailReport? Analyze(string text)
    {
        var h = MailHeaders.Parse(text);
        if (!h.Any(x => x.Name.Equals("From", StringComparison.OrdinalIgnoreCase) || x.Name.Equals("Received", StringComparison.OrdinalIgnoreCase))) return null;

        var (name, from) = MailHeaders.Mailbox(h.First("From"));
        var domain = MailHeaders.DomainOf(from);
        var (_, reply) = MailHeaders.Mailbox(h.First("Reply-To"));
        var (_, envelope) = MailHeaders.Mailbox(h.First("Return-Path"));
        // Servers add their lines at the top, so the first one comes from the last server; older ones may be forged.
        var (server, results) = Results(h.First("Authentication-Results") ?? h.First("ARC-Authentication-Results"));
        if (results.Count == 0 && h.First("Received-SPF") is { } spf) results = [new("spf", spf.Split(' ', 2)[0].ToLowerInvariant(), MailHeaders.DomainOf(envelope) is { Length: > 0 } d ? d : null)];
        var signature = h.First("DKIM-Signature");

        return new(MailHeaders.Decode(h.First("Subject")), name, from, domain, MailHeaders.Decode(h.First("To")), MailHeaders.Date(h.First("Date")),
            reply.Length > 0 ? reply : null, envelope.Length > 0 ? envelope : null, h.First("Message-ID"), Judge(results, domain), server, results,
            Warnings(h, name, from, domain, reply), SpamSign(h), MailHeaders.Hops(h), Tag(signature, "s"), Tag(signature, "d"));
    }

    internal static (string? Server, IReadOnlyList<AuthResult> Results) Results(string? value)
    {
        if (value is null) return (null, []);
        var parts = InParentheses().Replace(value, " ").Split(';').Select(p => p.Trim()).ToList();
        if (parts[0].StartsWith("i=", StringComparison.Ordinal) && parts.Count > 1) parts.RemoveAt(0); // ARC instance number
        var list = new List<AuthResult>();
        foreach (var part in parts)
            if (Method().Match(part) is { Success: true } m)
            {
                var method = m.Groups[1].Value.ToLowerInvariant();
                var keys = method switch { "spf" => "smtp.mailfrom|smtp.helo", "dkim" => "header.d|header.i", _ => "header.from" };
                var about = Regex.Match(part, $@"(?:{keys.Replace(".", @"\.")})=([^\s;]+)", RegexOptions.IgnoreCase) is { Success: true } a ? a.Groups[1].Value.Trim('"').ToLowerInvariant() : null;
                if (about?.Contains('@') == true) about = MailHeaders.DomainOf(about);
                list.Add(new(method, m.Groups[2].Value.ToLowerInvariant(), about));
            }
        return (Method().IsMatch(parts[0]) ? null : parts[0].Split(' ')[0], list);
    }

    /// <summary>DMARC decides when present. Without it, a passed SPF or DKIM counts only for the domain shown in From.</summary>
    internal static MailVerdict Judge(IReadOnlyList<AuthResult> results, string from)
    {
        var dmarc = results.Where(r => r.Method == "dmarc").Select(r => r.Result).FirstOrDefault();
        if (dmarc == "pass") return MailVerdict.Verified;
        if (dmarc == "fail") return MailVerdict.Failed;
        if (results.Any(r => r.Method is "spf" or "dkim" && r.Result == "pass" && Related(r.Domain, from))) return MailVerdict.Verified;
        return results.Any(r => r.Method is "spf" or "dkim" && r.Result is "fail" or "softfail") ? MailVerdict.Failed : MailVerdict.Unknown;
    }

    /// <summary>Same domain or one is part of the other: mail.example.com and example.com.</summary>
    internal static bool Related(string? a, string? b) =>
        !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) && (a == b || a.EndsWith("." + b, StringComparison.Ordinal) || b.EndsWith("." + a, StringComparison.Ordinal));

    private static List<MailWarning> Warnings(IReadOnlyList<Header> h, string name, string from, string domain, string reply)
    {
        var list = new List<MailWarning>();
        if (AddressInName().Match(name) is { Success: true } shown && !Related(MailHeaders.DomainOf(shown.Value), domain)) list.Add(new("nameShowsOther", shown.Value));
        if (reply.Length > 0 && !Related(MailHeaders.DomainOf(reply), domain)) list.Add(new("replyElsewhere", reply));
        if (domain.Split('.').Any(p => p.StartsWith("xn--", StringComparison.Ordinal))) list.Add(new("lookalikeLetters", Unicode(domain)));
        if (h.All("From").Count() > 1) list.Add(new("severalFrom", from));
        return list;
    }

    private static string Unicode(string domain)
    {
        try { return new System.Globalization.IdnMapping().GetUnicode(domain); } catch (ArgumentException) { return domain; }
    }

    private static string? SpamSign(IReadOnlyList<Header> h)
    {
        if (h.First("X-Forefront-Antispam-Report") is { } ms && Scl().Match(ms) is { Success: true } m) return Microsoft(m.Groups[1].Value);
        if (h.First("X-MS-Exchange-Organization-SCL") is { } scl) return Microsoft(scl.Trim());
        if (h.First("X-Spam-Status") is { } s) return s.StartsWith("Yes", StringComparison.OrdinalIgnoreCase) ? "spam" : "clean";
        if (h.First("X-Spam-Flag") is { } f) return f.Trim().Equals("YES", StringComparison.OrdinalIgnoreCase) ? "spam" : "clean";
        return null;
        static string? Microsoft(string level) => int.TryParse(level, out var n) ? n >= 5 ? "spam" : "clean" : null;
    }

    private static string? Tag(string? signature, string tag) =>
        signature is not null && Regex.Match(signature, $@"(?:^|;)\s*{tag}=([^;\s]+)") is { Success: true } m ? m.Groups[1].Value.ToLowerInvariant() : null;

    [GeneratedRegex(@"\([^()]*\)")] private static partial Regex InParentheses();
    [GeneratedRegex(@"^(spf|dkim|dmarc)\s*=\s*(\w+)", RegexOptions.IgnoreCase)] private static partial Regex Method();
    [GeneratedRegex(@"[\w.+-]+@[\w-]+(?:\.[\w-]+)+")] private static partial Regex AddressInName();
    [GeneratedRegex(@"(?:^|;)\s*SCL:(-?\d+)")] private static partial Regex Scl();
}
