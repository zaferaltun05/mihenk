using System.IO.Compression;
using System.Text;
using Toolbox.Core.Mail;

namespace Toolbox.Core.Tests;

public class MailTests
{
    private const string Good = """
        Received: from mx.example.net (mx.example.net [203.0.113.9]) by inbox.example.org with ESMTPS id 1; Tue, 22 Dec 2026 10:00:42 +0000 (UTC)
        Received: from app.example.com ([198.51.100.4])
         by mx.example.net with ESMTP; Tue, 22 Dec 2026 12:59:40 +0300
        Authentication-Results: inbox.example.org;
         spf=pass (domain of bounce.example.com designates 203.0.113.9 as permitted; dmarc=fail is only a comment) smtp.mailfrom=info@bounce.example.com;
         dkim=pass header.d=example.com header.s=s1;
         dmarc=pass (p=REJECT) header.from=example.com
        DKIM-Signature: v=1; a=rsa-sha256; d=example.com; s=s1; h=from; b=abc
        From: =?utf-8?B?w5ZkZW1l?= =?utf-8?Q?_Birimi?= <info@example.com>
        Subject: =?iso-8859-9?Q?Fatura_=FEubat?=
        Date: Tue, 22 Dec 2026 12:59:38 +0300

        From: not a header any more
        """;

    [Fact]
    public void Reads_sender_result_and_route()
    {
        var r = MailAnalyzer.Analyze(Good)!;
        Assert.Equal(("Ödeme Birimi", "info@example.com", "Fatura şubat"), (r.FromName, r.FromAddress, r.Subject));
        Assert.Equal(MailVerdict.Verified, r.Verdict);
        Assert.Equal("inbox.example.org", r.CheckedBy);
        Assert.Equal(["spf pass bounce.example.com", "dkim pass example.com", "dmarc pass example.com"], r.Results.Select(x => $"{x.Method} {x.Result} {x.Domain}"));
        Assert.Equal(("s1", "example.com"), (r.DkimSelector, r.DkimDomain));
        Assert.Equal(["app.example.com", "mx.example.net"], r.Hops.Select(h => h.From));
        Assert.Equal((null, 62.0), (r.Hops[0].DelaySeconds, r.Hops[1].DelaySeconds));
        Assert.Equal("198.51.100.4", r.Hops[0].Address);
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void Only_the_newest_result_counts()
    {
        var forged = "Authentication-Results: mx.example.org; dmarc=fail header.from=bank.example\nAuthentication-Results: mx.example.org; dmarc=pass header.from=bank.example\nFrom: a@bank.example\n";
        Assert.Equal(MailVerdict.Failed, MailAnalyzer.Analyze(forged)!.Verdict);
    }

    [Fact]
    public void A_pass_for_another_domain_does_not_prove_the_sender()
    {
        var r = MailAnalyzer.Analyze("Authentication-Results: mx; spf=pass smtp.mailfrom=x@bulk.example; dkim=pass header.d=bulk.example\nFrom: Bank <a@bank.example>\n")!;
        Assert.Equal(MailVerdict.Unknown, r.Verdict);
        Assert.False(MailAnalyzer.Related("notbank.example", "bank.example"));
    }

    [Fact]
    public void Notices_the_usual_tricks()
    {
        var r = MailAnalyzer.Analyze("From: \"destek@banka.example\" <x@other.example>\nReply-To: y@third.example\nX-Forefront-Antispam-Report: CIP:1.2.3.4;SCL:6;SRV:\n")!;
        Assert.Equal(["nameShowsOther", "replyElsewhere"], r.Warnings.Select(w => w.Code));
        Assert.Equal("spam", r.SpamSign);
        Assert.Equal("lookalikeLetters", MailAnalyzer.Analyze("From: a@xn--pple-43d.example\n")!.Warnings.Single().Code);
        Assert.Null(MailAnalyzer.Analyze("just some text\nwithout headers"));
    }

    private sealed class FakeDns(Dictionary<string, string[]> records) : ITextLookup
    {
        public IReadOnlyList<string> Text(string name) => records.GetValueOrDefault(name) ?? [];
        public bool HasMail(string name) => true;
    }

    [Fact]
    public void Checks_what_a_domain_publishes()
    {
        var dns = new FakeDns(new()
        {
            ["ok.example"] = ["other", "v=spf1 include:_spf.ok.example mx -all"], ["_spf.ok.example"] = ["v=spf1 a:x.example include:_spf.ok.example ~all"],
            ["_dmarc.ok.example"] = ["v=DMARC1; p=reject"], ["s1._domainkey.ok.example"] = ["v=DKIM1; p="],
            ["many.example"] = ["v=spf1 " + string.Join(' ', Enumerable.Range(0, 11).Select(i => $"include:n{i}.example")) + " +all"], ["_dmarc.many.example"] = ["v=DMARC1; sp=none; p=none"],
        });
        var ok = DomainCheck.Run("ok.example", "s1", dns);
        Assert.Equal((4, "reject"), (ok.SpfLookups, ok.Policy));
        Assert.Equal(["dkimRevoked"], ok.Problems);
        Assert.Equal("reject", DomainCheck.Run("mail.ok.example", null, dns).Policy);
        Assert.Equal(["spfTooMany", "spfOpen", "dmarcWatching"], DomainCheck.Run("many.example", null, dns).Problems);
        Assert.Equal(["spfMissing", "dmarcMissing"], DomainCheck.Run("none.example", null, dns).Problems);
        Assert.Equal("example.com", DomainCheck.Normalize(" https://Example.com/x "));
        Assert.Equal("example.com", DomainCheck.Normalize("me@example.com"));
        Assert.Null(DomainCheck.Normalize("not a domain"));
    }

    [Fact]
    public void Adds_up_reports_from_every_packing()
    {
        static string Report(string id, int count, string spf) => $"<feedback><report_metadata><org_name>mail.example</org_name><report_id>{id}</report_id><date_range><begin>1766275200</begin><end>1766361600</end></date_range></report_metadata><policy_published><domain>d.example</domain></policy_published><record><row><source_ip>192.0.2.1</source_ip><count>{count}</count><policy_evaluated><disposition>{(spf == "pass" ? "none" : "reject")}</disposition><dkim>fail</dkim><spf>{spf}</spf></policy_evaluated></row><identifiers><header_from>d.example</header_from></identifiers><auth_results><spf><domain>d.example</domain></spf></auth_results></record></feedback>";
        using var dir = new TempDir();
        File.WriteAllText(dir["a.xml"], Report("1", 5, "pass"));
        using (var gz = new GZipStream(File.Create(dir["b.xml.gz"]), CompressionLevel.Fastest)) gz.Write(Encoding.UTF8.GetBytes(Report("2", 3, "fail")));
        using (var zip = ZipFile.Open(dir["c.zip"], ZipArchiveMode.Create)) using (var w = new StreamWriter(zip.CreateEntry("r.xml").Open())) w.Write(Report("1", 5, "pass")); // the first one again
        File.WriteAllText(dir["bad.xml"], "<!DOCTYPE x [<!ENTITY a \"b\">]><feedback>&a;</feedback>");
        var s = DmarcReports.Read(Directory.GetFiles(dir.Path));
        Assert.Equal((8, 5), (s.Messages, s.Passed));
        Assert.Equal(3, Assert.Single(s.Sources).Stopped);
        Assert.Equal(["bad.xml"], s.Unreadable);
    }

    [Theory, InlineData(200), InlineData(6000)]
    public void Reads_the_header_out_of_an_outlook_file(int length)
    {
        var text = "From: a@example.com\r\nX: " + new string('x', length);
        Assert.Equal(text, OutlookMessage.ReadHeaders(Msg(text)));
        Assert.True(OutlookMessage.Is(Msg(text)));
        var broken = Msg(text);
        broken[48] = 0x77; broken[49] = 0x77;
        Assert.Throws<InvalidDataException>(() => OutlookMessage.ReadHeaders(broken));
    }

    /// <summary>A compound file with one stream: FAT, directory, mini FAT, then the data (in the small stream below 4096 bytes).</summary>
    private static byte[] Msg(string text)
    {
        var data = Encoding.Unicode.GetBytes(text);
        var small = data.Length < 4096;
        int sectors = (data.Length + 511) / 512, minis = (data.Length + 63) / 64;
        var f = new byte[512 * (4 + sectors)];
        void U32(int at, uint v) => BitConverter.TryWriteBytes(f.AsSpan(at), v);
        new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }.CopyTo(f, 0);
        f[30] = 9; f[32] = 6; U32(44, 1); U32(48, 1); U32(56, 4096); U32(60, 2); U32(64, 1); U32(68, 0xFFFFFFFE); U32(76, 0);
        for (var i = 1; i < 109; i++) U32(76 + i * 4, 0xFFFFFFFF);
        for (var i = 0; i < 128; i++) { U32(512 + i * 4, 0xFFFFFFFF); U32(1536 + i * 4, 0xFFFFFFFF); }
        U32(512, 0xFFFFFFFD); U32(516, 0xFFFFFFFE); U32(520, 0xFFFFFFFE);
        for (var i = 0; i < sectors; i++) U32(512 + (3 + i) * 4, i == sectors - 1 ? 0xFFFFFFFE : (uint)(4 + i));
        for (var i = 0; small && i < minis; i++) U32(1536 + i * 4, i == minis - 1 ? 0xFFFFFFFE : (uint)(i + 1));
        void Entry(int i, string name, uint start, int size) { Encoding.Unicode.GetBytes(name).CopyTo(f, 1024 + i * 128); f[1024 + i * 128 + 64] = (byte)(name.Length * 2 + 2); U32(1024 + i * 128 + 116, start); U32(1024 + i * 128 + 120, (uint)size); }
        Entry(0, "Root Entry", small ? 3 : 0xFFFFFFFE, small ? data.Length : 0);
        Entry(1, "__substg1.0_007D001F", small ? 0u : 3u, data.Length);
        data.CopyTo(f, 2048);
        return f;
    }
}

internal sealed class TempDir : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("mihenk-test-").FullName;
    public string this[string name] => System.IO.Path.Combine(Path, name);
    public void Dispose() => Directory.Delete(Path, true);
}
