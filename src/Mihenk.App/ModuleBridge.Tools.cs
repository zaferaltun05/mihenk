using System.Text;
using System.Text.Json;
using Toolbox.Core;
using Toolbox.Core.Certificates;
using Toolbox.Core.Firewall;
using Toolbox.Core.IpPlan;
using Toolbox.Core.Mail;
using Toolbox.Core.Network;
using Toolbox.Core.Redaction;
using Toolbox.Core.Snapshots;
using Toolbox.Core.Steps;
using WinDoctor.Core.Repair;

namespace Mihenk.App;

/// <summary>Mail, certificates, firewall, IP plan, network settings, comparisons, covering and recorded steps.</summary>
internal sealed partial class ModuleBridge
{
    private readonly string _data;
    private readonly PlanStore _plans;
    private readonly ProfileStore _profiles;
    private readonly SnapshotStore _snapshots;
    private List<CertificateInfo> _certificates = [];
    private IReadOnlyList<FirewallRule> _rules = [];
    private IReadOnlyList<Change> _changes = [];
    private CancellationTokenSource? _snapshotCts, _coverCts;
    private PictureDocument? _cover;
    private StepRecorder? _steps;
    private StepBar? _stepBar;

    private async Task<object?> InvokeToolAsync(string method, JsonElement p) => method switch
    {
        "dialog.open" => await PickFilesAsync(Str(p, "kind") ?? "", Flag(p, "many")),

        "mail.read" => ReadMail(p),
        "mail.domain" => CheckDomain(p),
        "mail.dmarc" => DmarcReports.Read(Texts(p, "paths")),

        "cert.list" => await ReadCertificatesAsync(),
        "cert.add" => await AddServerAsync(Str(p, "address") ?? ""),
        "cert.remove" => RemoveServer(Str(p, "place") ?? ""),
        "cert.file" => ReadCertificateFile(p),
        "cert.calendar" => await SaveAsync("mihenk-sertifikalar.ics", "Takvim (*.ics)|*.ics", f => File.WriteAllText(f, CertificateCheck.Calendar(_certificates, DateTime.Now, c => _isTurkish() ? $"Sertifika {c.Until:dd.MM.yyyy} günü bitiyor: {c.Name}" : $"Certificate ends on {c.Until:yyyy-MM-dd}: {c.Name}"))),

        "plan.load" => Plan(_plans.Load()),
        "plan.save" => SavePlan(p.GetProperty("networks").Deserialize<List<PlannedNetwork>>(Json) ?? []),
        "plan.split" => Subnet.Parse(Str(p, "cidr"))?.Split(p.GetProperty("prefix").GetInt32()).Select(s => s.ToString()).ToList() ?? [],
        "plan.export" => await SaveAsync("mihenk-ip-plani.csv", "CSV (*.csv)|*.csv", f => File.WriteAllText(f, PlanStore.ToCsv(_plans.Load()), new UTF8Encoding(true))),
        "plan.import" => SavePlan([.. _plans.Load().Concat(PlanStore.FromCsv(File.ReadAllText(Str(p, "path") ?? ""))).DistinctBy(n => JsonSerializer.Serialize(n with { Id = "", Gateway = n.Gateway ?? "", Note = n.Note ?? "" }, Json))]),

        "profile.load" => new { adapters = Adapters.Read(), profiles = _profiles.Load() },
        "profile.save" => _profiles.Save(p.GetProperty("profiles").Deserialize<List<NetworkProfile>>(Json) ?? []),
        "profile.check" => new { problem = Settings(p).Problem(), commands = Settings(p).Problem() is null ? ProfileScript.Commands(p.GetProperty("adapter").GetInt32(), Settings(p)).Select(c => "netsh " + c) : [] },
        "profile.apply" => await ApplyProfileAsync(p),

        "firewall.list" => _rules = FirewallRules.Read(),
        "firewall.off" => FirewallRules.SwitchedOff(),
        "firewall.switch" => await ElevatedAsync("firewall", FirewallScript.Switch(FindRules(p), Flag(p, "on"))),
        "firewall.block" => await ElevatedAsync("firewall", FirewallScript.Block(Str(p, "path") ?? "")),
        "firewall.remove" => await ElevatedAsync("firewall", FirewallScript.Remove(FindRules(p).Single())),

        "snapshot.list" => _snapshots.List(),
        "snapshot.take" => _snapshots.Save(TakeSnapshot(Str(p, "scope") ?? "", Str(p, "name") ?? "")),
        "snapshot.cancel" => Cancel(_snapshotCts),
        "snapshot.compare" => CompareSnapshots(_snapshots.Load(Str(p, "before") ?? ""), p),
        "snapshot.reports" => Changes(Recorder.Compare(Recorder.FromPolicyReport(Str(p, "before") ?? ""), Recorder.FromPolicyReport(Str(p, "after") ?? ""))),
        "snapshot.delete" => DeleteSnapshot(Str(p, "id") ?? ""),
        "snapshot.export" => await SaveAsync("mihenk" + SnapshotStore.Extension, $"Mihenk (*{SnapshotStore.Extension})|*{SnapshotStore.Extension}", f => _snapshots.Export(Str(p, "id") ?? "", f)),
        "snapshot.import" => _snapshots.Import(Str(p, "path") ?? ""),
        "snapshot.csv" => await SaveAsync($"mihenk-farklar-{DateTime.Now:yyyyMMdd}.csv", "CSV (*.csv)|*.csv", f => File.WriteAllText(f, string.Concat(_changes.Select(c => Csv.Line(c.Kind.ToString(), c.Path, c.Before ?? "", c.After ?? ""))), new UTF8Encoding(true))),

        "cover.open" => await OpenCoverAsync(Str(p, "path") ?? ""),
        "cover.page" => await CoverPageAsync(p.GetProperty("index").GetInt32()),
        "cover.find" => await FindPersonalDataAsync(),
        "cover.cancel" => Cancel(_coverCts),
        "cover.save" => await SaveCoverAsync(p),
        "cover.office" => await CleanOfficeAsync(Str(p, "path") ?? ""),

        "steps.start" => await StartStepsAsync(),
        "steps.stop" => await StopStepsAsync(),
        "steps.list" => new { recording = _stepBar is not null, steps = _steps?.Steps ?? [] },
        "steps.picture" => _steps?.Picture(p.GetProperty("id").GetInt32()) is { } png ? DataUrl(png, "png") : null,
        "steps.clear" => ClearSteps(),
        "steps.export" => await ExportStepsAsync(p),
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
                "mail" => "E-mail (*.eml;*.msg;*.txt)|*.eml;*.msg;*.txt", "dmarc" => "DMARC (*.xml;*.gz;*.zip)|*.xml;*.gz;*.zip", "cert" => "*.pfx;*.p12;*.pem;*.cer;*.crt;*.p7b|*.pfx;*.p12;*.pem;*.cer;*.crt;*.p7b",
                "csv" => "CSV (*.csv)|*.csv", "program" => "*.exe|*.exe", "xml" => "XML (*.xml)|*.xml", "snapshot" => $"Mihenk (*{SnapshotStore.Extension})|*{SnapshotStore.Extension}",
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

    // ---- certificates --------------------------------------------------------------------------

    private string ServersFile => Path.Combine(_data, "certificate-servers.json");
    private List<string> Servers() => File.Exists(ServersFile) ? JsonSerializer.Deserialize<List<string>>(File.ReadAllText(ServersFile)) ?? [] : [];
    private object Certificates() => new { items = _certificates.OrderBy(c => c.Error is null ? 1 : 0).ThenBy(c => c.Until) };

    private async Task<object> ReadCertificatesAsync()
    {
        var now = DateTime.Now;
        var servers = Task.WhenAll(Servers().Select(s => CertificateCheck.Endpoint(s) is { } e ? CertificateCheck.ServerAsync(e.Host, e.Port, now, default) : null).OfType<Task<CertificateInfo>>());
        var stores = CertificateCheck.Stores(now);
        _certificates = [.. await servers.ConfigureAwait(false), .. stores];
        return Certificates();
    }

    private async Task<object> AddServerAsync(string address)
    {
        var e = CertificateCheck.Endpoint(address) ?? throw new ArgumentException(address);
        var info = await CertificateCheck.ServerAsync(e.Host, e.Port, DateTime.Now, default).ConfigureAwait(false);
        File.WriteAllText(ServersFile, JsonSerializer.Serialize(Servers().Append(info.Place).Distinct()));
        _certificates = [.. _certificates.Where(c => c.Source != "server" || c.Place != info.Place), info];
        return Certificates();
    }

    private object RemoveServer(string place)
    {
        File.WriteAllText(ServersFile, JsonSerializer.Serialize(Servers().Where(s => s != place)));
        _certificates = [.. _certificates.Where(c => c.Source != "server" || c.Place != place)];
        return Certificates();
    }

    /// <summary>The password is used for this one read and kept nowhere.</summary>
    private object ReadCertificateFile(JsonElement p)
    {
        try
        {
            var found = CertificateCheck.File(Str(p, "path") ?? "", Str(p, "password"), DateTime.Now);
            _certificates = [.. _certificates.Where(c => found.All(f => f.Id != c.Id)), .. found];
            return Certificates();
        }
        catch (System.Security.Cryptography.CryptographicException) { return new { locked = true }; }
    }

    // ---- IP plan and network settings ----------------------------------------------------------

    private static object Plan(IReadOnlyList<PlannedNetwork> networks) => new
    {
        networks, problems = PlanStore.Check(networks),
        facts = networks.Select(n => Subnet.Parse(n.Cidr) is { } s ? new { id = n.Id, mask = Subnet.Text(s.Mask), first = Subnet.Text(s.FirstHost), last = Subnet.Text(s.LastHost), usable = s.Usable, prefix = s.Prefix, free = PlanStore.NextFree(n) } : null).Where(f => f is not null),
    };

    private object SavePlan(IReadOnlyList<PlannedNetwork> networks) { _plans.Save(networks); return Plan(_plans.Load()); }

    private static IpSettings Settings(JsonElement p) => p.GetProperty("settings").Deserialize<IpSettings>(Json) ?? throw new ArgumentException("settings");

    private static async Task<object> ApplyProfileAsync(JsonElement p)
    {
        var adapter = Adapters.Read().FirstOrDefault(a => a.Index == p.GetProperty("adapter").GetInt32()) ?? throw new InvalidOperationException("The adapter is no longer there.");
        if (adapter.Several) throw new InvalidOperationException("The adapter has several addresses.");
        return await ElevatedAsync("network", ProfileScript.Build(adapter.Index, Settings(p), adapter.Settings, Flag(p, "guard", true))).ConfigureAwait(false);
    }

    /// <summary>Only rules from the list that was shown.</summary>
    private List<FirewallRule> FindRules(JsonElement p) { var ids = Texts(p, "ids").ToHashSet(); return [.. _rules.Where(r => ids.Contains(r.Id))]; }

    // ---- comparisons ---------------------------------------------------------------------------

    private Snapshot TakeSnapshot(string scope, string name)
    {
        var cts = new CancellationTokenSource();
        Interlocked.Exchange(ref _snapshotCts, cts)?.Cancel();
        return Recorder.Take(scope, name, n => Emit("snapshot.progress", new { count = n }), cts.Token);
    }

    private object CompareSnapshots(Snapshot before, JsonElement p) =>
        Changes(Recorder.Compare(before, Str(p, "after") is { } id ? _snapshots.Load(id) : TakeSnapshot(before.Scope, "")));

    private object Changes(IReadOnlyList<Change> changes)
    {
        _changes = changes;
        return new { total = changes.Count, changes = changes.Take(3000) };
    }

    private object DeleteSnapshot(string id) { _snapshots.Delete(id); return _snapshots.List(); }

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

    // ---- recorded steps ------------------------------------------------------------------------

    private Task<bool> StartStepsAsync() => _form.OnUi(() =>
    {
        if (_stepBar is not null) return true;
        _steps?.Dispose();
        _steps = null;
        var bar = new StepBar(_isTurkish());
        _steps = new StepRecorder(s => { Emit("steps.added", s); bar.Count(_steps?.Steps.Count ?? 0); });
        bar.Finished += (_, _) => { _ = StopStepsAsync(); };
        _stepBar = bar;
        bar.Show();
        _form.WindowState = FormWindowState.Minimized;
        return true;
    });

    private Task<bool> StopStepsAsync() => _form.OnUi(() =>
    {
        if (_stepBar is not { } bar) return false;
        _stepBar = null;
        _steps?.Stop();
        bar.Dispose();
        _form.ShowFromTray();
        Emit("steps.done", new { });
        return true;
    });

    private object ClearSteps() { _steps?.Dispose(); _steps = null; return new { }; }

    private sealed record StepText(int Id, string Text, IReadOnlyList<Box>? Boxes);

    private async Task<object> ExportStepsAsync(JsonElement p)
    {
        var recorded = _steps ?? throw new InvalidOperationException("Nothing is recorded.");
        var title = Str(p, "title") ?? "Mihenk";
        var wanted = p.GetProperty("steps").Deserialize<List<StepText>>(Json) ?? [];
        var known = recorded.Steps.ToDictionary(s => s.Id);
        List<GuideStep> Steps() => [.. wanted.Where(w => known.ContainsKey(w.Id) && recorded.Picture(w.Id) is not null).Select(w => new GuideStep(w.Text, StepRecorder.Finish(recorded.Picture(w.Id)!, known[w.Id].X, known[w.Id].Y, w.Boxes ?? [])))];
        var name = string.Concat(title.Split(Path.GetInvalidFileNameChars())).Trim(' ', '.') is { Length: > 0 } n ? n[..Math.Min(60, n.Length)] : "Mihenk";
        var path = "";
        var picked = await SaveAsync(name + ".html", "HTML (*.html)|*.html|PDF (*.pdf)|*.pdf|Markdown (*.md)|*.md", f => path = f).ConfigureAwait(false);
        if (path.Length == 0) return picked;
        if (path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) GuideWriter.Markdown(path, title, Steps());
        else
        {
            var html = GuideWriter.Html(title, _isTurkish() ? "tr" : "en", Steps());
            if (path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) await _form.PrintPdfAsync(html, path).ConfigureAwait(false);
            else await File.WriteAllTextAsync(path, html).ConfigureAwait(false);
        }
        return picked;
    }
}
