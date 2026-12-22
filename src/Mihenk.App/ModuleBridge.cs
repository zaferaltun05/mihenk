using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using BatteryScope.Core.Analysis;
using BatteryScope.Core.Models;
using BatteryScope.Core.Reports;
using BatteryScope.Core.Storage;
using DiskLens.Core.Models;
using DiskLens.Core.Scanning;
using FilePilot.Core.Engine;
using FilePilot.Core.Models;
using HelpdeskKit.Core.Bundle;
using HelpdeskKit.Core.Models;
using HelpdeskKit.Core.Privacy;
using InternetEvidence.Core.Settings;
using LogLens.Core.Indexing;
using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;
using Mihenk.App.Windows;
using NetCheck.Core.Diagnostics;
using NetCheck.Core.Models;
using NetCheck.Core.Reports;
using WinDoctor.Core.Analysis;
using WinDoctor.Core.Models;
using WinDoctor.Core.Repair;
using WinDoctor.Core.Reports;
using WinDoctor.Core.Windows;
using LogLevel = LogLens.Core.Indexing.LogLevel;

namespace Mihenk.App;

/// <summary>
/// Serves every module except the internet monitor, which keeps its own dispatcher. Same envelope as
/// BridgeDispatcher. Runs off the UI thread; only dialogs and the clipboard go through the form.
/// </summary>
internal sealed partial class ModuleBridge
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly MainForm _form;
    private readonly Func<bool> _isTurkish;
    private readonly Action<string> _send;
    private readonly HistoryStore _battery;
    private readonly OperationExecutor _files;

    private SystemObservations? _health;
    private IReadOnlyList<CapacityHistoryPoint>? _capacity;
    private DiagnosticReport? _netReport;
    private CancellationTokenSource? _netCts, _diskCts;
    private DiskScanReport? _disk;
    private DryRunPlan? _plan;
    private SystemSnapshot? _system;
    private StreamingLogIndex? _log;
    private IReadOnlyList<InstalledProgram> _programs = [];
    private int _repairing;
    private string _actionLog = "";

    public ModuleBridge(MainForm form, AppPaths paths, Func<bool> isTurkish, Action<string> send)
    {
        _form = form;
        _isTurkish = isTurkish;
        _send = send;
        _battery = new HistoryStore(Path.Combine(paths.DataDir, "battery-history.jsonl"));
        _files = new OperationExecutor(Path.Combine(paths.DataDir, "file-journals"));
        _devices = new LanRadar.Core.Memory(Path.Combine(paths.DataDir, "devices.json"));
        _data = paths.DataDir;
        _plans = new(Path.Combine(_data, "ip-plan.json"));
        _profiles = new(Path.Combine(_data, "network-profiles.json"));
        _snapshots = new(Path.Combine(_data, "snapshots"));
    }

    /// <summary>Returns false when the method belongs to another dispatcher.</summary>
    public async Task<bool> TryHandleAsync(string json)
    {
        string? id = null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var method = Str(root, "method") ?? "";
            if (method.Split('.')[0] is not ("dialog" or "health" or "battery" or "net" or "disk" or "files" or "kit" or "log" or "lan" or "port" or "backup" or "mail" or "cert" or "plan" or "profile" or "firewall" or "snapshot" or "cover" or "steps")) return false;
            id = Str(root, "id");
            var p = root.TryGetProperty("params", out var pp) ? pp : default;
            var result = await InvokeAsync(method, p).ConfigureAwait(false);
            _send(JsonSerializer.Serialize(new { type = "response", id, ok = true, result }, Json));
        }
        catch (Exception ex)
        {
            if (id is null) return false;
            var code = ex is OperationCanceledException ? "cancelled" : ex is DirectoryNotFoundException or FileNotFoundException ? "not_found" : "failed";
            Trace.TraceWarning($"Module call failed: {ex}");
            _send(JsonSerializer.Serialize(new { type = "response", id, ok = false, error = new { code, message = ex.Message } }, Json));
        }
        return true;
    }

    private void Emit(string name, object data) => _send(JsonSerializer.Serialize(new { type = "event", name, data }, Json));

    private async Task<object?> InvokeAsync(string method, JsonElement p) => method switch
    {
        "dialog.folder" => await PickFolderAsync(),
        "dialog.log" => await PickLogAsync(),

        "health.scan" => ScanHealth(),
        "health.fix" => await RunFixAsync(Str(p, "fixId") ?? ""),
        "health.startup" => StartupPrograms.Read(),
        "health.startupSet" => StartupPrograms.Set(Str(p, "id") ?? "", Flag(p, "enabled")),
        "health.open" => OpenSettings(Str(p, "page") ?? ""),
        "health.export" => await SaveAsync($"mihenk-saglik-{DateTime.Now:yyyyMMdd}.html", "HTML (*.html)|*.html",
            f => File.WriteAllText(f, DoctorReportExporter.ToHtml(HealthEvaluator.Evaluate(_health ??= WindowsScanner.ScanAll(), DoctorLang), DoctorLang), Encoding.UTF8)),

        "battery.read" => ReadBattery(),
        "battery.export" => await SaveAsync($"mihenk-pil-{DateTime.Now:yyyyMMdd}.html", "HTML (*.html)|*.html",
            f => File.WriteAllText(f, BatteryReportExporter.ToHtml(BatteryHealthCalculator.Evaluate(WindowsBatteryReader.ReadLiveSnapshot(), BatteryLang), _capacity ?? [], BatteryLang), Encoding.UTF8)),

        "net.run" => await RunNetworkTestAsync(p),
        "net.cancel" => Cancel(_netCts),
        "net.export" => _netReport is null ? new { saved = false } : await SaveAsync($"mihenk-ag-{DateTime.Now:yyyyMMdd-HHmm}.html", "HTML (*.html)|*.html",
            f => File.WriteAllText(f, ReportExporter.ToHtml(_netReport), Encoding.UTF8)),

        "lan.scan" => await ScanDevicesAsync(Str(p, "adapter")),
        "lan.cancel" => Cancel(_lanCts),
        "lan.label" => LabelDevice(Str(p, "mac") ?? "", Str(p, "label")),
        "lan.forget" => ForgetDevice(Str(p, "mac") ?? ""),
        "lan.open" => OpenDevice(Str(p, "mac") ?? ""),
        "port.list" => ReadPorts(),
        "port.close" => ClosePortOwner(p.GetProperty("pid").GetInt32()),

        "backup.run" => CompareBackup(p),
        "backup.cancel" => Cancel(_backupCts),
        "backup.export" => await ExportBackupAsync(p),

        "disk.drives" => DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady)
            .Select(d => new { name = d.Name, label = d.VolumeLabel, totalBytes = d.TotalSize, freeBytes = d.AvailableFreeSpace }).ToList(),
        "disk.scan" => ScanDisk(p),
        "disk.cancel" => Cancel(_diskCts),
        "disk.reveal" => Reveal(Str(p, "path") ?? ""),
        "disk.recycle" => Recycle(Str(p, "path") ?? ""),
        "disk.export" => _disk is null ? new { saved = false } : await SaveAsync($"mihenk-disk-{DateTime.Now:yyyyMMdd}.csv", "CSV (*.csv)|*.csv",
            f => File.WriteAllText(f, DirectoryScanner.ToCsv(_disk), new UTF8Encoding(true))),

        "disk.programs" => _programs = ReadPrograms(),
        "disk.uninstall" => Uninstall(Str(p, "id") ?? ""),

        "files.preview" => _plan = PreviewFiles(p),
        "files.apply" => ApplyPlan(),
        "files.history" => _files.ListJournals(),
        "files.undo" => _files.Undo(Str(p, "batchId") ?? ""),

        "kit.read" => ReadSystem(p),
        "kit.copy" => await CopySummaryAsync(p),
        "kit.action" => RunAction(p),
        "kit.export" => await ExportBundleAsync(p),

        "log.crash" => CrashLog.Info(),
        "log.crashOpen" => CrashLog.Open(),
        "log.open" => OpenLog(Str(p, "path") ?? ""),
        "log.page" => new { lines = _log is null ? [] : _log.ReadPage(Math.Max(1, p.GetProperty("startLine").GetInt64()), 200, Str(p, "query"), Flag(p, "regex"), Level(p)) },
        "log.tail" => new { lines = _log is null ? [] : _log.ReadAppendedTail(p.GetProperty("lastLine").GetInt64()) },
        "log.windows" => WindowsEvents(Str(p, "channel") == "Application" ? "Application" : "System"),
        "log.export" => _log is null ? new { saved = false } : await SaveAsync($"mihenk-log-{DateTime.Now:yyyyMMdd}.log", "Log (*.log)|*.log",
            f => _log.ExportFilteredStream(f, Str(p, "query"), Flag(p, "regex"), Level(p))),
        _ => await InvokeToolAsync(method, p),
    };

    private DoctorLanguage DoctorLang => _isTurkish() ? DoctorLanguage.Tr : DoctorLanguage.En;
    private BatteryLanguage BatteryLang => _isTurkish() ? BatteryLanguage.Tr : BatteryLanguage.En;
    private KitLanguage KitLang => _isTurkish() ? KitLanguage.Tr : KitLanguage.En;

    // ---- dialogs -------------------------------------------------------------------------------

    private Task<string?> PickFolderAsync() => _form.OnUi(() =>
    {
        using var dlg = new FolderBrowserDialog { UseDescriptionForTitle = true, Description = _isTurkish() ? "Klasör seçin" : "Choose a folder" };
        return dlg.ShowDialog(_form) == DialogResult.OK ? dlg.SelectedPath : null;
    });

    private Task<string?> PickLogAsync() => _form.OnUi(() =>
    {
        using var dlg = new OpenFileDialog { Filter = "Log (*.log;*.txt)|*.log;*.txt|*.*|*.*" };
        return dlg.ShowDialog(_form) == DialogResult.OK ? dlg.FileName : null;
    });

    private async Task<object> SaveAsync(string fileName, string filter, Action<string> write)
    {
        var path = await _form.OnUi(() =>
        {
            using var dlg = new SaveFileDialog { FileName = fileName, Filter = filter };
            return dlg.ShowDialog(_form) == DialogResult.OK ? dlg.FileName : null;
        }).ConfigureAwait(false);
        if (path is null) return new { saved = false };
        write(path);
        return new { saved = true, path };
    }

    // ---- health and battery --------------------------------------------------------------------

    private object ScanHealth()
    {
        var o = _health = WindowsScanner.ScanAll();
        return new
        {
            report = HealthEvaluator.Evaluate(o, DoctorLang),
            // Startup commands stay out: they can hold paths and arguments nobody needs to see here.
            observed = new { o.Disks, o.TempFiles, startup = o.StartupItems.Where(s => s.Enabled).Select(s => s.Name).ToList(), startupOff = o.StartupItems.Count(s => !s.Enabled),
                o.Drives, o.PendingReboot, o.UpdateFailures, o.EventGroups, o.CriticalEvents72h, o.DriverIssues, o.CoreServices },
        };
    }

    private async Task<object> RunFixAsync(string fixId)
    {
        if (RepairOperation.All.FirstOrDefault(o => o.Id == fixId) is { } repair)
        {
            if (Interlocked.Exchange(ref _repairing, 1) == 1) throw new InvalidOperationException(_isTurkish() ? "Başka bir onarım sürüyor." : "Another repair is running.");
            try { return await RepairRunner.RunAsync(repair, percent => Emit("health.repair", new { id = fixId, percent })); }
            finally { Volatile.Write(ref _repairing, 0); }
        }
        if (fixId == "clean-temp")
        {
            var r = HealthEvaluator.CleanOldTempFiles(Path.GetTempPath(), TimeSpan.FromHours(24));
            return new { ok = true, deleted = r.DeletedFiles, skipped = r.SkippedLockedFiles, freedBytes = r.FreedBytes };
        }
        var (ok, message) = WindowsScanner.ExecuteConfirmedFix(fixId);
        return new { ok, message };
    }

    /// <summary>Only these pages of Windows can be opened from the interface.</summary>
    private static object OpenSettings(string page)
    {
        var uri = page switch
        {
            "update" => "ms-settings:windowsupdate",
            "store" => "ms-windows-store://downloadsandupdates",
            "apps" => "ms-settings:appsfeatures",
            "firewall" => "windowsdefender://network/",
            _ => throw new ArgumentException(page),
        };
        Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
        return new { };
    }

    private object ReadBattery()
    {
        var snap = WindowsBatteryReader.ReadLiveSnapshot();
        if (snap.IsPresent)
        {
            _battery.Append(snap);
            _capacity ??= WindowsBatteryReader.TryReadPowerCfgHistory()?.History ?? [];
        }
        return new { assessment = BatteryHealthCalculator.Evaluate(snap, BatteryLang), capacity = _capacity ?? [] };
    }

    // ---- network test --------------------------------------------------------------------------

    private async Task<DiagnosticReport> RunNetworkTestAsync(JsonElement p)
    {
        if (!TargetValidator.TryNormalize(Str(p, "target") ?? "google.com", out var host, out var error)) throw new ArgumentException(error);
        var quick = Flag(p, "quick");
        var cts = new CancellationTokenSource();
        Interlocked.Exchange(ref _netCts, cts)?.Cancel();
        var report = await new DiagnosticRunner().RunAsync(
            new DiagnosticOptions { TargetHost = host, QuickMode = quick, RedactSensitive = true, Language = _isTurkish() ? DiagnosticLanguage.Tr : DiagnosticLanguage.En },
            (r, done, total) => { if (!quick) Emit("net.progress", new { check = r, done, total }); }, cts.Token).ConfigureAwait(false);
        if (!quick) _netReport = report;
        return report;
    }

    private static object Cancel(CancellationTokenSource? cts) { cts?.Cancel(); return new { }; }

    // ---- disk ----------------------------------------------------------------------------------

    private DiskScanReport ScanDisk(JsonElement p)
    {
        var path = Str(p, "path") ?? "";
        if (!Directory.Exists(path)) throw new DirectoryNotFoundException(path);
        var cts = new CancellationTokenSource();
        Interlocked.Exchange(ref _diskCts, cts)?.Cancel();
        long last = 0;
        return _disk = DirectoryScanner.Scan(path, Flag(p, "duplicates"), 60, cts.Token, (files, bytes) =>
        {
            var now = Environment.TickCount64;
            if (now - Interlocked.Read(ref last) < 150) return;
            Interlocked.Exchange(ref last, now);
            Emit("disk.progress", new { files, bytes });
        });
    }

    private static object Reveal(string path)
    {
        if (File.Exists(path)) Process.Start("explorer.exe", $"/select,\"{path}\"");
        else if (Directory.Exists(path)) Process.Start("explorer.exe", $"\"{path}\"");
        return new { };
    }

    /// <summary>Recycle Bin only, and only for files the last scan reported.</summary>
    private object Recycle(string path)
    {
        var known = _disk is not null && (_disk.LargestFiles.Any(f => f.FullPath == path) || _disk.DuplicateGroups.Any(g => g.Paths.Contains(path)));
        if (!known) throw new InvalidOperationException("The file is not part of the last scan.");
        if (!File.Exists(path)) throw new FileNotFoundException(path);
        FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
        return new { };
    }

    // ---- installed programs --------------------------------------------------------------------

    private static IReadOnlyList<InstalledProgram> ReadPrograms()
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        return InstalledPrograms.Read(Registry.CurrentUser, machine, Environment.SystemDirectory);
    }

    /// <summary>Starts the program's own uninstaller with the command that was shown; Mihenk removes nothing itself.</summary>
    private object Uninstall(string id)
    {
        var program = _programs.FirstOrDefault(x => x.Id == id) ?? throw new InvalidOperationException("The program is not in the list.");
        if (program.Command is null) throw new InvalidOperationException("The program has no uninstaller.");
        var (file, arguments) = CommandLine.Split(program.Command);
        try
        {
            using var p = Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = true, WorkingDirectory = Path.IsPathRooted(file) ? Path.GetDirectoryName(file) : Environment.SystemDirectory });
        }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223) { return new { refused = true }; }
        _ = Task.Run(() => WatchRemovalAsync(id));
        return new { refused = false };
    }

    /// <summary>Uninstallers often hand over to a second process, so the registry entry tells when it is done.</summary>
    private async Task WatchRemovalAsync(string id)
    {
        for (var end = DateTime.UtcNow.AddMinutes(20); DateTime.UtcNow < end;)
        {
            await Task.Delay(2000).ConfigureAwait(false);
            var now = ReadPrograms();
            if (now.Any(x => x.Id == id)) continue;
            Emit("disk.programs", _programs = now);
            return;
        }
    }

    // ---- file organizer ------------------------------------------------------------------------

    private static DryRunPlan PreviewFiles(JsonElement p)
    {
        var rules = p.GetProperty("rules").Deserialize<List<FileRule>>(Json) ?? [];
        foreach (var r in rules.Where(r => r.Type == RuleType.RegexReplace)) _ = new System.Text.RegularExpressions.Regex(r.Param1); // a broken pattern is reported, not skipped
        return RuleEngine.BuildPlan(Str(p, "folder") ?? "", rules, Flag(p, "includeSubfolders"));
    }

    private ExecutionJournal ApplyPlan()
    {
        var plan = Interlocked.Exchange(ref _plan, null) ?? throw new InvalidOperationException("Preview the changes first.");
        return _files.Execute(plan);
    }

    // ---- support bundle ------------------------------------------------------------------------

    private static MaskingOptions Mask(JsonElement p) => new()
    {
        MaskUserName = Flag(p, "maskUser", true),
        MaskMachineName = Flag(p, "maskHost", true),
        MaskPrivateIps = Flag(p, "maskIp", true),
        MaskMacAddresses = Flag(p, "maskMac", true),
    };

    private object ReadSystem(JsonElement p)
    {
        if (_system is null || Flag(p, "refresh")) _system = SystemCollector.Collect();
        return new
        {
            summary = SupportBundleBuilder.BuildTicketSummary(_system, Mask(p), KitLang),
            manifest = SupportBundleBuilder.PreviewManifest(_system, Mask(p), KitLang, _actionLog),
            actions = SupportBundleBuilder.QuickActions,
        };
    }

    private Task<bool> CopySummaryAsync(JsonElement p)
    {
        var text = SupportBundleBuilder.BuildTicketSummary(_system ??= SystemCollector.Collect(), Mask(p), KitLang);
        return _form.OnUi(() => { Clipboard.SetText(text); return true; });
    }

    private object RunAction(JsonElement p)
    {
        _system ??= SystemCollector.Collect();
        var id = Str(p, "actionId") ?? "";
        var r = SystemCollector.RunQuickAction(id);
        _actionLog = $"[{DateTime.UtcNow:O}] {id} (exit {r.ExitCode})\n{r.Output}\n\n" + _actionLog;
        return new { ok = r.Success, output = PrivacyMasker.MaskText(r.Output, Mask(p), _system.UserName, _system.MachineName) };
    }

    private Task<object> ExportBundleAsync(JsonElement p)
    {
        var mask = Mask(p);
        var system = _system ??= SystemCollector.Collect();
        return SaveAsync($"mihenk-destek-{DateTime.Now:yyyyMMdd-HHmm}.zip", "ZIP (*.zip)|*.zip",
            f => SupportBundleBuilder.CreateZipBundle(f, system, mask, KitLang, _actionLog));
    }

    // ---- logs ----------------------------------------------------------------------------------

    private object OpenLog(string path)
    {
        _log = StreamingLogIndex.Build(path);
        return new { summary = _log.Summary, lines = _log.ReadPage(1, 200) };
    }

    private object WindowsEvents(string channel)
    {
        _log = null;
        var lines = new List<LogLine>();
        using var log = new EventLog(channel);
        var total = log.Entries.Count;
        for (var i = total - 1; i >= Math.Max(0, total - 200); i--)
        {
            using var e = log.Entries[i];
            var level = e.EntryType switch
            {
                EventLogEntryType.Error or EventLogEntryType.FailureAudit => LogLevel.Error,
                EventLogEntryType.Warning => LogLevel.Warn,
                _ => LogLevel.Info,
            };
            var msg = (e.Message ?? "").ReplaceLineEndings(" ");
            lines.Add(new LogLine(total - i, level, e.TimeGenerated.ToString("yyyy-MM-dd HH:mm:ss"), $"{e.Source}: {(msg.Length > 300 ? msg[..300] + "…" : msg)}"));
        }
        return new { lines };
    }

    // ---- parameters ----------------------------------------------------------------------------

    private static string? Str(JsonElement e, string n) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool Flag(JsonElement e, string n, bool fallback = false) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : fallback;

    private static LogLevel? Level(JsonElement p) => Enum.TryParse<LogLevel>(Str(p, "level"), true, out var l) ? l : null;
}
