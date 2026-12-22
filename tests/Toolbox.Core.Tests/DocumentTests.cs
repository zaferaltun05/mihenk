using System.Drawing;
using System.IO.Compression;
using System.Text;
using Toolbox.Core.Redaction;

namespace Toolbox.Core.Tests;

public class DocumentTests
{
    private static Bitmap Page(string text)
    {
        var b = new Bitmap(1200, 600);
        using var g = Graphics.FromImage(b);
        g.Clear(Color.White);
        using var font = new Font("Arial", 40, GraphicsUnit.Pixel);
        g.DrawString(text, font, Brushes.Black, 60, 60);
        return b;
    }

    [Fact]
    public async Task Saves_a_pdf_that_windows_can_open_with_the_parts_covered()
    {
        using var dir = new TempDir();
        using (var p = Page("Secret 123")) p.Save(dir["in.png"]);
        using (var source = await PictureDocument.OpenAsync(dir["in.png"])) await source.SaveAsync(dir["one.pdf"], new Dictionary<int, IReadOnlyList<Box>>(), _ => { }, default);
        using var pdf = await PictureDocument.OpenAsync(dir["one.pdf"]);
        Assert.True(pdf.IsPdf);
        Assert.Equal(1, pdf.Pages);
        await pdf.SaveAsync(dir["two.pdf"], new Dictionary<int, IReadOnlyList<Box>> { [0] = [new(.04, .08, .4, .15)] }, _ => { }, default);
        using var again = await PictureDocument.OpenAsync(dir["two.pdf"]);
        using var page = await again.PageAsync(0, 1200);
        Assert.Equal(2.0, (double)page.Width / page.Height, 0.02);
        for (var x = .05; x < .43; x += .01) Assert.True(page.GetPixel((int)(x * page.Width), (int)(.15 * page.Height)).GetBrightness() < .08);
        Assert.True(page.GetPixel(page.Width - 20, page.Height - 20).GetBrightness() > .95);
        await Assert.ThrowsAsync<IOException>(() => pdf.SaveAsync(dir["one.pdf"], new Dictionary<int, IReadOnlyList<Box>>(), _ => { }, default));
        Assert.Empty(Directory.GetFiles(dir.Path, "*.new"));
    }

    [Fact]
    public void Suggests_personal_data_on_the_right_words()
    {
        static List<Word> Line(string s) => [.. s.Split(' ').Select((w, i) => new Word(w, i * .1, .5, .09, .02))];
        IEnumerable<string> Kinds(string s) => PersonalData.Match(Line(s)).Select(f => f.Kind);
        var mail = Assert.Single(PersonalData.Match(Line("Mail: ali@example.com today")));
        Assert.Equal("email", mail.Kind);
        Assert.InRange(mail.Box.X, .09, .1);
        Assert.InRange(mail.Box.W, .09, .1);
        Assert.Equal(["iban"], Kinds("IBAN TR33 0006 1005 1978 6457 8413 26"));
        Assert.Equal(["id", "phone"], Kinds("TC 10000000146 Tel 0532 123 45 67"));
        Assert.Equal(["card"], Kinds("4111 1111 1111 1111"));
        Assert.Equal(["phone"], Kinds("Telefon: 0532 000 OO OO"));
        Assert.Empty(Kinds("Toplam 1.250,00 TL 2026-12-22 sayfa 14"));
    }

    [Fact]
    public async Task Finds_an_address_in_a_picture()
    {
        if (!PersonalData.Available) return; // Windows without text recognition, as on some build servers
        using var page = Page("Contact ali.veli@example.com now");
        Assert.Contains(await PersonalData.FindAsync(page), f => f.Kind == "email" && f.Box.X is > .1 and < .3);
    }

    [Fact]
    public void Removes_the_author_from_a_word_file_and_says_what_stays()
    {
        using var dir = new TempDir();
        using (var zip = ZipFile.Open(dir["a.docx"], ZipArchiveMode.Create))
            foreach (var (name, text) in new[] { ("[Content_Types].xml", "<Types/>"), ("docProps/core.xml", "<cp:coreProperties xmlns:cp=\"c\" xmlns:dc=\"d\"><dc:creator>Ali Veli</dc:creator></cp:coreProperties>"), ("word/document.xml", "<w:document xmlns:w=\"w\"><w:del w:id=\"1\">eski ş</w:del></w:document>"), ("word/comments.xml", "<x/>") })
                using (var w = new StreamWriter(zip.CreateEntry(name).Open())) w.Write(text);
        var r = OfficeCleaner.Clean(dir["a.docx"], dir["b.docx"]);
        Assert.Equal(["creator: Ali Veli"], r.Removed);
        Assert.Equal(["changes", "comments"], r.Left);
        using var clean = ZipFile.OpenRead(dir["b.docx"]);
        string Read(string n) { using var s = new StreamReader(clean.GetEntry(n)!.Open()); return s.ReadToEnd(); }
        Assert.DoesNotContain("Ali", Read("docProps/core.xml"));
        Assert.Contains("eski ş", Read("word/document.xml"));
        Assert.Equal(4, clean.Entries.Count);
    }

    [Fact]
    public void Finds_properties_under_other_names_and_drops_the_preview()
    {
        using var dir = new TempDir();
        const string rel = "http://schemas.openxmlformats.org/";
        using (var zip = ZipFile.Open(dir["a.docx"], ZipArchiveMode.Create))
            foreach (var (name, text) in new[]
            {
                ("[Content_Types].xml", "<Types xmlns=\"t\"><Override PartName=\"/docProps/thumbnail.emf\" ContentType=\"image/x-emf\"/><Override PartName=\"/word/document.xml\" ContentType=\"d\"/></Types>"),
                ("_rels/.rels", $"<Relationships xmlns=\"r\"><Relationship Id=\"1\" Type=\"{rel}package/2006/relationships/metadata/core-properties\" Target=\"/Meta/Kim.xml\"/><Relationship Id=\"2\" Type=\"{rel}package/2006/relationships/metadata/thumbnail\" Target=\"docProps/thumbnail.emf\"/><Relationship Id=\"3\" Type=\"{rel}officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>"),
                ("meta/kim.xml", "<c><creator>Ali Veli</creator></c>"), ("DOCPROPS/APP.XML", "<p><Company>Ali Ltd</Company></p>"), ("docProps/thumbnail.emf", "picture"),
                ("word/document.xml", "<d/>"), ("word/header1.xml", "<w:hdr xmlns:w=\"w\"><w:rPrChange w:author=\"Ali\"/></w:hdr>"), ("word/people.xml", "<p/>"),
            })
                using (var w = new StreamWriter(zip.CreateEntry(name).Open())) w.Write(text);
        var r = OfficeCleaner.Clean(dir["a.docx"], dir["b.docx"]);
        Assert.Equal(["creator: Ali Veli", "Company: Ali Ltd"], r.Removed);
        Assert.Equal(["changes", "people"], r.Left);
        using var clean = ZipFile.OpenRead(dir["b.docx"]);
        string Read(string n) { using var s = new StreamReader(clean.GetEntry(n)!.Open()); return s.ReadToEnd(); }
        Assert.Null(clean.GetEntry("docProps/thumbnail.emf"));
        Assert.DoesNotContain("thumbnail", Read("_rels/.rels") + Read("[Content_Types].xml"));
        Assert.Contains("word/document.xml", Read("_rels/.rels"));
        Assert.DoesNotContain("Ali", Read("meta/kim.xml") + Read("DOCPROPS/APP.XML"));
    }

    [Theory]
    [InlineData("meta/k%C4%B1m%20a.xml", "meta/k%C4%B1m%20a.xml", true)]
    [InlineData("meta/k\u0131m a.xml", "/meta/k%C4%B1m%20a.xml", true)]
    [InlineData("meta\\a.xml", "meta/a.xml", true)]
    [InlineData("meta/a.xml", "meta/other.xml", false)]
    public void Compares_part_names_however_they_are_written(string entry, string target, bool found)
    {
        using var dir = new TempDir();
        using (var zip = ZipFile.Open(dir["a.docx"], ZipArchiveMode.Create))
            foreach (var (name, text) in new[] { ("[Content_Types].xml", "<Types/>"), ("_rels/.rels", $"<R><Relationship Type=\"x/core-properties\" Target=\"{target}\"/></R>"), (entry, "<c><creator>Ali Veli</creator></c>") })
                using (var w = new StreamWriter(zip.CreateEntry(name).Open())) w.Write(text);
        var r = OfficeCleaner.Clean(dir["a.docx"], dir["b.docx"]);
        Assert.Equal(found ? ["creator: Ali Veli"] : [], r.Removed);
        Assert.Equal(found ? [] : ["unchecked"], r.Left);
        using var clean = ZipFile.OpenRead(dir["b.docx"]);
        using var s = new StreamReader(clean.Entries[2].Open());
        Assert.Equal(!found, s.ReadToEnd().Contains("Ali"));
    }
}
