using System.Drawing;
using System.IO.Compression;
using System.Text;
using Toolbox.Core.Redaction;
using Toolbox.Core.Snapshots;
using Toolbox.Core.Steps;
using Microsoft.Win32;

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
    public void Compares_two_moments_of_the_registry()
    {
        var name = @"Software\MihenkTest-" + Guid.NewGuid().ToString("N");
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(name);
            key.SetValue("Stays", 1); key.SetValue("Changes", new string('a', 500)); key.SetValue("Goes", "x");
            // Only this branch is compared, so a busy computer cannot disturb the test.
            Snapshot Take() { var s = Recorder.Take("user", "t", _ => { }, default); return s with { Values = new(s.Values.Where(v => v.Key.Contains(name)).ToDictionary(), StringComparer.OrdinalIgnoreCase) }; }
            var before = Take();
            key.SetValue("Changes", new string('a', 499) + "b"); key.DeleteValue("Goes"); key.CreateSubKey("New").Dispose();
            using var dir = new TempDir();
            var store = new SnapshotStore(dir.Path);
            var id = store.Save(before).Id;
            Assert.Equal(["Changed Changes", "Removed Goes", "Added "], Recorder.Compare(store.Load(id), Take()).Select(c => $"{c.Kind} {c.Path.Split('\\')[^1]}"));
            store.Export(id, dir["out"]);
            Assert.NotEqual(id, store.Import(dir["out"]).Id);
            Assert.Equal(2, store.List().Count);
            store.Delete(id);
            Assert.Single(store.List());
            Assert.Throws<ArgumentException>(() => store.Load(@"..\..\x"));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(name, false); }
    }

    [Fact]
    public void Compares_policy_reports_by_name_not_by_order()
    {
        using var dir = new TempDir();
        static string Report(params string[] p) => "<Rsop xmlns=\"r\"><ReadTime>" + Guid.NewGuid() + "</ReadTime>" + string.Concat(p.Select(x => $"<Policy><Name>{x.Split('=')[0]}</Name><State>{x.Split('=')[1]}</State></Policy>")) + "</Rsop>";
        File.WriteAllText(dir["a.xml"], Report("One=Enabled", "Two=Enabled"));
        File.WriteAllText(dir["b.xml"], Report("Two=Disabled", "One=Enabled"));
        var change = Assert.Single(Recorder.Compare(Recorder.FromPolicyReport(dir["a.xml"]), Recorder.FromPolicyReport(dir["b.xml"])));
        Assert.Equal((@"Rsop\Policy [Two]\State", "Enabled", "Disabled"), (change.Path, change.Before, change.After));
        File.WriteAllText(dir["c.xml"], "<x/>");
        Assert.Throws<InvalidDataException>(() => Recorder.FromPolicyReport(dir["c.xml"]));
    }

    [Fact]
    public void Writes_guides_with_escaped_text_and_covered_pictures()
    {
        using var page = Page("Password");
        var done = StepRecorder.Finish(Pictures.Png(page), .5, .5, [new(0, 0, .2, .3)]);
        using (var shown = new Bitmap(new MemoryStream(done))) Assert.Equal(Color.Black.ToArgb(), shown.GetPixel(30, 30).ToArgb());
        var html = GuideWriter.Html("A <b>", "tr", [new("Click <Save>", done)]);
        Assert.Contains("1. Click &lt;Save&gt;", html);
        Assert.DoesNotContain("<b>", html);
        using var dir = new TempDir();
        GuideWriter.Markdown(dir["my guide.md"], "T", [new("a_b", done)]);
        Assert.Contains("1. a\\_b", File.ReadAllText(dir["my guide.md"]));
        Assert.True(File.Exists(dir[@"my guide-images\01.png"]));
    }
}
