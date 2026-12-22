using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Toolbox.Core.Certificates;

/// <param name="Source">"user", "machine", "file" or "server".</param>
/// <param name="Problems">Codes; the interface has the words.</param>
public sealed record CertificateInfo(string Id, string Source, string Place, string Name, string Issuer, IReadOnlyList<string> Names, DateTime From, DateTime Until, int DaysLeft, string Key, string Signature, bool HasPrivateKey, IReadOnlyList<string> Problems, string? Error = null);

/// <summary>Reads certificates and says what is wrong with them. Nothing is installed, changed or removed.</summary>
public static class CertificateCheck
{
    public const int SoonDays = 30;

    public static CertificateInfo Describe(X509Certificate2 c, string source, string place, DateTime now, IEnumerable<string>? extra = null)
    {
        var problems = new List<string>();
        var days = (int)Math.Floor((c.NotAfter - now).TotalDays);
        if (c.NotAfter <= now) problems.Add("expired");
        else if (c.NotBefore > now) problems.Add("notYet");
        else if (days < SoonDays) problems.Add("soon");
        var self = c.SubjectName.RawData.AsSpan().SequenceEqual(c.IssuerName.RawData);
        using var rsa = c.GetRSAPublicKey();
        using var ec = c.GetECDsaPublicKey();
        if (rsa is { KeySize: < 2048 }) problems.Add("weakKey");
        // The signature of a self-signed certificate protects nothing, so its algorithm does not matter.
        if (!self && c.SignatureAlgorithm.Value is "1.2.840.113549.1.1.5" or "1.2.840.113549.1.1.4" or "1.2.840.10045.4.1") problems.Add("weakSignature");
        problems.AddRange(extra ?? []);
        var name = c.GetNameInfo(X509NameType.SimpleName, false);
        return new($"{source}|{place}|{c.Thumbprint}", source, place, c.FriendlyName.Length > 0 ? c.FriendlyName : name.Length > 0 ? name : c.Subject, c.GetNameInfo(X509NameType.SimpleName, true),
            [.. c.Extensions.OfType<X509SubjectAlternativeNameExtension>().SelectMany(x => x.EnumerateDnsNames().Concat(x.EnumerateIPAddresses().Select(i => i.ToString())))],
            c.NotBefore, c.NotAfter, days, rsa is not null ? $"RSA {rsa.KeySize}" : ec is not null ? $"ECC {ec.KeySize}" : c.PublicKey.Oid.FriendlyName ?? "?", c.SignatureAlgorithm.FriendlyName ?? "?", c.HasPrivateKey, problems);
    }

    /// <summary>Certificates this computer uses to identify itself, not the authorities Windows trusts.</summary>
    public static IReadOnlyList<CertificateInfo> Stores(DateTime now)
    {
        var list = new List<CertificateInfo>();
        foreach (var (location, source) in new[] { (StoreLocation.LocalMachine, "machine"), (StoreLocation.CurrentUser, "user") })
            foreach (var name in new[] { "My", "WebHosting", "Remote Desktop" })
                try
                {
                    using var store = new X509Store(name, location);
                    store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
                    foreach (var c in store.Certificates) using (c) list.Add(Describe(c, source, name, now));
                }
                catch (CryptographicException) { } // the store does not exist here
        return [.. list.DistinctBy(c => c.Id)];
    }

    /// <summary>Reads .pfx, .p12, .pem, .cer, .crt and .p7b. Throws CryptographicException when a password is needed or wrong.</summary>
    public static IReadOnlyList<CertificateInfo> File(string path, string? password, DateTime now)
    {
        var bytes = System.IO.File.ReadAllBytes(path);
        X509Certificate2Collection all = [];
        switch (X509Certificate2.GetCertContentType(bytes))
        {
            case X509ContentType.Pkcs12: all = X509CertificateLoader.LoadPkcs12Collection(bytes, password, X509KeyStorageFlags.EphemeralKeySet); break;
            case X509ContentType.Pkcs7:
                var signed = new System.Security.Cryptography.Pkcs.SignedCms();
                signed.Decode(bytes);
                all.AddRange(signed.Certificates);
                break;
            default:
                var text = System.Text.Encoding.ASCII.GetString(bytes);
                if (text.Contains("-----BEGIN CERTIFICATE", StringComparison.Ordinal)) all.ImportFromPem(text);
                else all.Add(X509CertificateLoader.LoadCertificate(bytes));
                break;
        }
        var list = all.Select(c => Describe(c, "file", Path.GetFileName(path), now)).ToList();
        foreach (var c in all) c.Dispose();
        return list;
    }

    /// <summary>"example.com", "example.com:8443" or "[::1]:443". Null when it is not an address.</summary>
    public static (string Host, int Port)? Endpoint(string text)
    {
        text = text.Trim();
        if (text.Contains("://", StringComparison.Ordinal)) text = Uri.TryCreate(text, UriKind.Absolute, out var full) ? full.Authority : "";
        if (text.Length == 0 || text.Contains('/') || text.Contains('@')) return null;
        return Uri.TryCreate("tls://" + text, UriKind.Absolute, out var u) && Uri.CheckHostName(u.Host.Trim('[', ']')) != UriHostNameType.Unknown ? (u.Host.Trim('[', ']'), u.Port > 0 ? u.Port : 443) : null;
    }

    public static async Task<CertificateInfo> ServerAsync(string host, int port, DateTime now, CancellationToken cancel)
    {
        var place = port == 443 ? host : $"{host}:{port}";
        CertificateInfo? found = null;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(TimeSpan.FromSeconds(8));
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(host, port, limit.Token).ConfigureAwait(false);
            var stream = tcp.GetStream();
            if (port == 3389) await AskRemoteDesktopForTlsAsync(stream, limit.Token).ConfigureAwait(false);
            // The certificate is only looked at and nothing is sent afterwards, so a faulty one is accepted here.
            await using var tls = new SslStream(stream, false, (_, c, chain, errors) =>
            {
                if (c is null) return false;
                var extra = new List<string>();
                if (errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch)) extra.Add("otherName");
                if (errors.HasFlag(SslPolicyErrors.RemoteCertificateChainErrors) && chain!.ChainStatus.Any(s => (s.Status & ~X509ChainStatusFlags.NotTimeValid) != 0)) extra.Add("notTrusted");
                found = Describe((X509Certificate2)c, "server", place, now, extra);
                return true;
            });
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, limit.Token).ConfigureAwait(false);
        }
        catch (Exception) when (found is not null) { } // the certificate arrived before the server ended the connection
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { return Unreachable("timeout"); }
        catch (Exception e) when (e is SocketException or IOException or AuthenticationException) { return Unreachable(e switch { AuthenticationException => "noTls", IOException => "closed", _ => e.Message }); }
        return found ?? Unreachable("noTls");

        CertificateInfo Unreachable(string why) => new($"server|{place}", "server", place, place, "", [], default, default, 0, "", "", false, ["unreachable"], why);
    }

    /// <summary>Remote Desktop starts TLS only after a short request of its own (MS-RDPBCGR 2.2.1.1).</summary>
    private static async Task AskRemoteDesktopForTlsAsync(NetworkStream stream, CancellationToken cancel)
    {
        byte[] ask = [3, 0, 0, 19, 14, 0xE0, 0, 0, 0, 0, 0, 1, 0, 8, 0, 3, 0, 0, 0];
        await stream.WriteAsync(ask, cancel).ConfigureAwait(false);
        await stream.ReadExactlyAsync(new byte[19], cancel).ConfigureAwait(false);
    }

    /// <summary>A calendar file with one all-day entry two weeks before each certificate ends.</summary>
    public static string Calendar(IEnumerable<CertificateInfo> list, DateTime now, Func<CertificateInfo, string> title)
    {
        static string Escape(string s) => s.Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").ReplaceLineEndings(" ");
        var lines = new List<string> { "BEGIN:VCALENDAR", "VERSION:2.0", "PRODID:-//Mihenk//Certificates//EN" };
        foreach (var c in list.Where(c => c.Error is null && c.Until > now))
        {
            var day = c.Until.AddDays(-14) > now ? c.Until.AddDays(-14) : now;
            lines.AddRange(["BEGIN:VEVENT", $"UID:{Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(c.Id)))[..32]}@mihenk", $"DTSTAMP:{now.ToUniversalTime():yyyyMMdd'T'HHmmss'Z'}",
                $"DTSTART;VALUE=DATE:{day:yyyyMMdd}", $"SUMMARY:{Escape(title(c))}", "END:VEVENT"]);
        }
        lines.Add("END:VCALENDAR");
        return string.Join("\r\n", lines.SelectMany(Fold)) + "\r\n";
    }

    /// <summary>Calendar lines hold at most 75 bytes; longer ones continue after a space.</summary>
    private static IEnumerable<string> Fold(string line)
    {
        var part = new System.Text.StringBuilder();
        var size = 0;
        foreach (var r in line.EnumerateRunes())
        {
            if (size + r.Utf8SequenceLength > 74) { yield return part.ToString(); part.Clear().Append(' '); size = 1; }
            part.Append(r); size += r.Utf8SequenceLength;
        }
        yield return part.ToString();
    }
}
