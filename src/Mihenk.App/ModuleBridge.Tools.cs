using System.Text;
using System.Text.Json;
using Toolbox.Core.Firewall;
using Toolbox.Core.Mail;
using Toolbox.Core.Redaction;
using WinDoctor.Core.Repair;

namespace Mihenk.App;

/// <summary>Mail, firewall and covering personal data.</summary>
internal sealed partial class ModuleBridge
{
    private IReadOnlyList<FirewallRule> _rules = [];
    private CancellationTokenSource? _coverCts;
    private PictureDocument? _cover;

    private async Task<object?> InvokeToolAsync(string method, JsonElement p) => method switch
    {
        "dialog.open" => await PickFilesAsync(Str(p, "kind") ?? "", Flag(p, "many")),

        "mail.read" => ReadMail(p),
        "mail.domain" => CheckDomain(p),
        "mail.dmarc" => DmarcReports.Read(Texts(p, "paths")),

        "firewall.list" => _rules = FirewallRules.Read(),
        "firewall.off" => FirewallRules.SwitchedOff(),
        "firewall.switch" => await ElevatedAsync("firewall", FirewallScript.Switch(FindRules(p), Flag(p, "on"))),
        "firewall.block" => await ElevatedAsync("firewall", FirewallScript.Block(Str(p, "path") ?? "")),
        "firewall.remove" => await ElevatedAsync("firewall", FirewallScript.Remove(FindRules(p).Single())),

        "cover.open" => await OpenCoverAsync(Str(p, "path") ?? ""),
        "cover.page" => await CoverPageAsync(p.GetProperty("index").GetInt32()),
        "cover.find" => await FindPersonalDataAsync(),
        "cover.cancel" => Cancel(_coverCts),
        "cover.save" => await SaveCoverAsync(p),
        "cover.office" => await CleanOfficeAsync(Str(p, "path") ?? ""),

        _ => throw new InvalidOperationException($"Unknown method '{method}'"),
    };

    private static IReadOnlyList<string> Texts(JsonElement p, string name) => p.TryGetProperty(name, out var v) ? v.Deserialize<List<string>>(Json) ?? [] : [];
    private static string DataUrl(byte[] picture, string kind) => $"data:image/{kind};base64,{Convert.ToBase64String(picture)}";

    private Task<string[]> PickFilesAsync(string kind, bool many) => _form.OnUi(() =>
    {
        using var dlg = new OpenFileDialog
        {
            Multiselect = many,
            Filter = kind switch
            {
                "mail" => "E-mail (*.eml;*.msg;*.txt)|*.eml;*.msg;*.txt", "dmarc" => "DMARC (*.xml;*.gz;*.zip)|*.xml;*.gz;*.zip",
                "program" => "*.exe|*.exe",
                "page" => "PDF, JPG, PNG|*.pdf;*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff", "office" => "Word, Excel, PowerPoint|*.docx;*.xlsx;*.pptx;*.docm;*.xlsm;*.pptm", _ => throw new ArgumentException(kind),
            },
        };
        return dlg.ShowDialog(_form) == DialogResult.OK ? dlg.FileNames : [];
    });

    /// <summary>Asks Windows for permission for this one script. See docs/ELEVATION.md.</summary>
    private static async Task<object> ElevatedAsync(string id, string script) => await RepairRunner.RunScriptAsync(id, script).ConfigureAwait(false);

    // ---- mail ----------------------------------------------------------------------------------

    private static object? ReadMail(JsonElement p)
    {
        if (Str(p, "path") is not { } path) return MailAnalyzer.Analyze(Str(p, "text") ?? "");
        using var file = File.OpenRead(path);
        if (file.Length > 200 << 20) throw new InvalidDataException("The file is too large.");
        Span<byte> head = stackalloc byte[8];
        file.ReadAtLeast(head, 8, false);
        file.Position = 0;
        if (OutlookMessage.Is(head))
        {
            var all = new byte[file.Length];
            file.ReadExactly(all);
            return OutlookMessage.ReadHeaders(all) is { } text ? MailAnalyzer.Analyze(text) : null;
        }
        using var reader = new StreamReader(file);
        var start = new char[MailHeaders.MaxChars];
        return MailAnalyzer.Analyze(new string(start, 0, reader.ReadBlock(start)));
    }

    private static object CheckDomain(JsonElement p) =>
        DomainCheck.Run(DomainCheck.Normalize(Str(p, "domain") ?? "") ?? throw new ArgumentException(Str(p, "domain")), Str(p, "selector")?.Trim() is { Length: > 0 } s && s.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_') ? s : null, new WindowsDns());

    // ---- firewall ------------------------------------------------------------------------------

    /// <summary>Only rules from the list that was shown.</summary>
    private List<FirewallRule> FindRules(JsonElement p) { var ids = Texts(p, "ids").ToHashSet(); return [.. _rules.Where(r => ids.Contains(r.Id))]; }

    // ---- covering personal data ----------------------------------------------------------------

    private async Task<object> OpenCoverAsync(string path)
    {
        var next = await PictureDocument.OpenAsync(path).ConfigureAwait(false);
        Interlocked.Exchange(ref _cover, next)?.Dispose();
        return new { name = Path.GetFileName(path), pages = next.Pages, isPdf = next.IsPdf, canFind = PersonalData.Available };
    }

    private PictureDocument Cover => _cover ?? throw new InvalidOperationException("No document is open.");

    private async Task<string> CoverPageAsync(int index)
    {
        using var page = await Cover.PageAsync(index, 1800).ConfigureAwait(false);
        return DataUrl(Pictures.Jpeg(page, 88), "jpeg");
    }

    private async Task<object> FindPersonalDataAsync()
    {
        var document = Cover;
        var cts = new CancellationTokenSource();
        Interlocked.Exchange(ref _coverCts, cts)?.Cancel();
        var all = new List<object>();
        for (var i = 0; i < document.Pages; i++)
        {
            cts.Token.ThrowIfCancellationRequested();
            Emit("cover.progress", new { page = i + 1, pages = document.Pages });
            using var page = await document.PageAsync(i, 2400).ConfigureAwait(false);
            all.AddRange((await PersonalData.FindAsync(page).ConfigureAwait(false)).Select(f => new { page = i, f.Kind, f.Text, f.Box }));
        }
        return all;
    }

    private async Task<object> SaveCoverAsync(JsonElement p)
    {
        var document = Cover;
        var boxes = p.GetProperty("boxes").Deserialize<Dictionary<int, IReadOnlyList<Box>>>(Json) ?? [];
        string name = Path.GetFileNameWithoutExtension(document.Path) + (_isTurkish() ? "-karartilmis" : "-covered"), path = "";
        var picked = await SaveAsync(name + (document.IsPdf ? ".pdf" : ".png"), document.IsPdf ? "PDF (*.pdf)|*.pdf" : "PNG (*.png)|*.png|JPG (*.jpg)|*.jpg|PDF (*.pdf)|*.pdf", f => path = f).ConfigureAwait(false);
        if (path.Length == 0) return picked;
        var cts = new CancellationTokenSource();
        Interlocked.Exchange(ref _coverCts, cts)?.Cancel();
        await document.SaveAsync(path, boxes, n => Emit("cover.progress", new { page = n, pages = document.Pages }), cts.Token).ConfigureAwait(false);
        return picked;
    }

    private async Task<object> CleanOfficeAsync(string path)
    {
        CleanResult? result = null;
        var ext = Path.GetExtension(path);
        var saved = await SaveAsync(Path.GetFileNameWithoutExtension(path) + (_isTurkish() ? "-temiz" : "-clean") + ext, $"*{ext}|*{ext}", f => result = OfficeCleaner.Clean(path, f)).ConfigureAwait(false);
        return new { file = saved, result };
    }
}
