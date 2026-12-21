using System.Text.Json;
using InternetEvidence.Core.Errors;
using InternetEvidence.Core.Json;
using InternetEvidence.Core.Localization;
using InternetEvidence.Core.Models;
using InternetEvidence.Core.Reports;
using InternetEvidence.Core.Settings;
using InternetEvidence.Core.Storage;

namespace InternetEvidence.Core.Bridge;

/// <summary>Windows-specific services the dispatcher needs (dialogs, shell, PDF printing, autostart).</summary>
public interface IHostServices
{
    string AppVersion { get; }
    string OsVersion { get; }
    string WebView2Version { get; }
    bool Portable { get; }
    string DataDir { get; }
    string RepositoryUrl { get; }

    /// <summary>Shows a Save dialog. Returns null when cancelled.</summary>
    Task<string?> PickSavePathAsync(string defaultFileName, string extension);
    Task PrintPdfAsync(string html, string path);
    void ShowInFolder(string path);
    void OpenFolder(string path);
    void OpenUrl(string url);
    void SetStartWithWindows(bool enabled);
    void SettingsApplied(AppSettings settings);
}

/// <summary>
/// Implements docs/BRIDGE-CONTRACT.md: parses requests, calls the core, serializes responses and
/// pushes events. Transport-agnostic: the host passes raw JSON in and receives JSON out.
/// </summary>
public sealed class BridgeDispatcher
{
    private readonly AppCore _core;
    private readonly IHostServices _host;
    private readonly Action<string> _send;
    private readonly HashSet<string> _exported = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeZoneInfo _tz;

    public BridgeDispatcher(AppCore core, IHostServices host, Action<string> send, TimeZoneInfo? tz = null)
    {
        _core = core;
        _host = host;
        _send = send;
        _tz = tz ?? TimeZoneInfo.Local;
        core.Monitor.StatusChanged += s => Emit("monitor.status", s);
        core.Monitor.OutageStarted += o => Emit("outage.started", o);
        core.Monitor.OutageEnded += o => Emit("outage.ended", o);
    }

    public string ResolvedLanguage => _core.Settings.Language switch
    {
        Language.En => "en",
        Language.Tr => "tr",
        _ => Strings.ResolveSystemLanguage(),
    };

    public void Emit(string name, object? data) =>
        _send(JsonSerializer.Serialize(new { type = "event", name, data }, JsonDefaults.Options));

    /// <summary>Handles one message from the UI. Never throws; errors become error responses.</summary>
    public async Task HandleAsync(string json)
    {
        string? id = null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Str(root, "type") != "request") return;
            id = Str(root, "id") ?? throw AppException.Invalid("id", "id is required");
            var method = Str(root, "method") ?? throw AppException.Invalid("method", "method is required");
            var p = root.TryGetProperty("params", out var pp) && pp.ValueKind == JsonValueKind.Object ? pp : default;
            var result = await InvokeAsync(method, p).ConfigureAwait(false);
            _send(JsonSerializer.Serialize(new { type = "response", id, ok = true, result = result ?? new { } }, JsonDefaults.Options));
        }
        catch (Exception ex)
        {
            if (id is null) return; // not a valid request: nothing to answer
            var (code, message, field) = ex switch
            {
                AppException a => (a.Code, a.Message, a.Field),
                JsonException => (ErrorCodes.InvalidParams, "Malformed parameters", null),
                IOException or UnauthorizedAccessException => (ErrorCodes.IoError, ex.Message, null),
                _ => (ErrorCodes.Internal, "Unexpected error", (string?)null),
            };
            if (code == ErrorCodes.Internal) System.Diagnostics.Trace.TraceError($"Bridge error: {ex}");
            _send(JsonSerializer.Serialize(new { type = "response", id, ok = false, error = new { code, message, field } }, JsonDefaults.Options));
        }
    }

    private async Task<object?> InvokeAsync(string method, JsonElement p)
    {
        var now = _core.Clock();
        switch (method)
        {
            case "app.getInfo":
                return new AppInfo
                {
                    Name = "Mihenk",
                    Version = _host.AppVersion,
                    Portable = _host.Portable,
                    DataDir = _host.DataDir,
                    OsVersion = _host.OsVersion,
                    WebView2Version = _host.WebView2Version,
                    ResolvedLanguage = ResolvedLanguage,
                    RepositoryUrl = _host.RepositoryUrl,
                };
            case "app.openDataFolder":
                _host.OpenFolder(_host.DataDir);
                return null;
            case "app.showInFolder":
                var path = Str(p, "path") ?? throw AppException.Invalid("path", "path is required");
                if (!_exported.Contains(path)) throw AppException.NotAllowed("Only files exported in this session can be shown", "path");
                _host.ShowInFolder(path);
                return null;
            case "app.openRepository":
                if (string.IsNullOrEmpty(_host.RepositoryUrl)) throw AppException.NotFound("No repository URL configured");
                _host.OpenUrl(_host.RepositoryUrl);
                return null;

            case "settings.get":
                return _core.Settings;
            case "settings.update":
                return await UpdateSettingsAsync(p).ConfigureAwait(false);

            case "targets.list":
                return _core.Monitor.ListTargets();
            case "targets.add":
            {
                var t = _core.Targets.Add(ReadTargetInput(p));
                await TargetsChangedAsync().ConfigureAwait(false);
                return t;
            }
            case "targets.update":
            {
                var patch = p.TryGetProperty("patch", out var pe) && pe.ValueKind == JsonValueKind.Object
                    ? pe.Deserialize<TargetPatch>(JsonDefaults.Options)!
                    : throw AppException.Invalid("patch", "patch must be an object");
                var t = _core.Targets.Update(Long(p, "id"), patch);
                await TargetsChangedAsync().ConfigureAwait(false);
                return _core.Monitor.ListTargets().FirstOrDefault(x => x.Id == t.Id) ?? t;
            }
            case "targets.remove":
                _core.Targets.Remove(Long(p, "id"));
                await TargetsChangedAsync().ConfigureAwait(false);
                return null;
            case "targets.test":
            {
                var input = ReadTargetInput(p);
                TargetRepository.Validate(input);
                var probe = new Target { Id = 0, Kind = input.Kind, Label = input.Label, Host = input.Host.Trim(), DnsQueryName = input.DnsQueryName };
                var net = new Probes.SystemNetworkInfo().GetSnapshot();
                var runner = new Probes.ProbeRunner(new Probes.SystemPinger(), new Probes.UdpDnsTransport(), new Probes.HostResolver());
                var r = await runner.ProbeAsync(probe, net, now, Math.Max(_core.Settings.TimeoutMs, 2000), CancellationToken.None).ConfigureAwait(false);
                return r.Result;
            }

            case "monitor.getStatus":
                return _core.Monitor.Status;
            case "monitor.setPaused":
                await _core.Monitor.SetPausedAsync(Bool(p, "paused")).ConfigureAwait(false);
                return _core.Monitor.Status;

            case "stats.summary":
            {
                var (from, to) = Range(p);
                return _core.Summaries.Build(from, to, now, _core.Targets.List().Select(t => t.Id));
            }
            case "stats.series":
            {
                var (from, to) = Range(p);
                var bucket = (int)Long(p, "bucketSec");
                IEnumerable<long> ids = p.TryGetProperty("targetIds", out var ti) && ti.ValueKind == JsonValueKind.Array
                    ? ti.EnumerateArray().Select(x => x.GetInt64()).ToList()
                    : _core.Targets.List(includeDisabled: false).Select(t => t.Id).ToList();
                var gaps = _core.Events.ListGaps(from, to);
                return _core.Measurements.Series(from, to, bucket, ids, gaps, _tz.GetUtcOffset(DateTimeOffset.FromUnixTimeMilliseconds(from)));
            }
            case "outages.list":
            {
                var (from, to) = Range(p);
                var limit = (int)Math.Clamp(OptLong(p, "limit") ?? 100, 1, 1000);
                var offset = (int)Math.Max(0, OptLong(p, "offset") ?? 0);
                var (total, items) = _core.Events.ListOutages(from, to, now, limit, offset);
                return new { total, items };
            }
            case "gaps.list":
            {
                var (from, to) = Range(p);
                return _core.Events.ListGaps(from, to);
            }

            case "reports.exportCsv":
            {
                var (from, to) = Range(p);
                var dataset = CsvExporter.ParseDataset(Str(p, "dataset"));
                var target = await _host.PickSavePathAsync(FileName($"internet-evidence-{Storage.Codes.ToCode(dataset)}", from, to, "csv"), "csv").ConfigureAwait(false);
                if (target is null) return new { saved = false, path = (string?)null };
                await using (var fs = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
                    _core.Csv.Write(fs, dataset, from, to, now);
                _exported.Add(target);
                return new { saved = true, path = target };
            }
            case "reports.exportPdf":
            {
                var (from, to) = Range(p);
                var lang = Str(p, "language") is "tr" ? "tr" : Str(p, "language") is "en" ? "en" : throw AppException.Invalid("language", "language must be en or tr");
                var target = await _host.PickSavePathAsync(FileName("internet-evidence-report", from, to, "pdf"), "pdf").ConfigureAwait(false);
                if (target is null) return new { saved = false, path = (string?)null };
                var model = _core.Reports.Build(from, to, now, _core.Settings, _host.AppVersion, _tz);
                var html = new ReportHtmlRenderer(Strings.For(lang), _tz).Render(model);
                await _host.PrintPdfAsync(html, target).ConfigureAwait(false);
                _exported.Add(target);
                return new { saved = true, path = target };
            }

            case "history.getUsage":
                return _core.History.GetUsage();
            case "history.delete":
            {
                long? before = p.ValueKind == JsonValueKind.Object && p.TryGetProperty("before", out var b) && b.ValueKind == JsonValueKind.Number ? b.GetInt64() : null;
                if (p.ValueKind != JsonValueKind.Object || !p.TryGetProperty("before", out _))
                    throw AppException.Invalid("before", "before is required (a timestamp, or null to delete everything)");
                var r = _core.History.Delete(before);
                Emit("history.changed", _core.History.GetUsage());
                return r;
            }
        }
        throw AppException.NotFound($"Unknown method '{method}'", "method");
    }

    private async Task<AppSettings> UpdateSettingsAsync(JsonElement p)
    {
        if (p.ValueKind != JsonValueKind.Object || !p.TryGetProperty("patch", out var patch))
            throw AppException.Invalid("patch", "patch is required");
        var previous = _core.Settings;
        var next = previous.ApplyPatch(patch);
        if (next.StartWithWindows != previous.StartWithWindows) _host.SetStartWithWindows(next.StartWithWindows);
        _core.SettingsStore.Save(next);
        _core.Settings = next;
        await _core.Monitor.ApplySettingsAsync(next).ConfigureAwait(false);
        _host.SettingsApplied(next);
        Emit("settings.changed", next);
        return next;
    }

    private async Task TargetsChangedAsync()
    {
        await _core.Monitor.TargetsChangedAsync().ConfigureAwait(false);
        Emit("targets.changed", _core.Monitor.ListTargets());
    }

    private string FileName(string prefix, long from, long to, string ext)
    {
        string D(long ts) => TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(ts), _tz).ToString("yyyyMMdd-HHmm", System.Globalization.CultureInfo.InvariantCulture);
        return $"{prefix}_{D(from)}_{D(to)}.{ext}";
    }

    private static TargetInput ReadTargetInput(JsonElement p)
    {
        if (p.ValueKind != JsonValueKind.Object) throw AppException.Invalid("kind", "Target input is required");
        try
        {
            return p.Deserialize<TargetInput>(JsonDefaults.Options) ?? throw AppException.Invalid("kind", "Target input is required");
        }
        catch (JsonException)
        {
            throw AppException.Invalid("kind", "kind must be icmp or dns");
        }
    }

    private static (long From, long To) Range(JsonElement p)
    {
        var from = Long(p, "from");
        var to = Long(p, "to");
        MeasurementRepository.ValidateRange(from, to);
        return (from, to);
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long? OptLong(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var l) ? l : null;

    private static long Long(JsonElement e, string name) =>
        OptLong(e, name) ?? throw AppException.Invalid(name, $"{name} must be an integer");

    private static bool Bool(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? v.GetBoolean()
            : throw AppException.Invalid(name, $"{name} must be a boolean");
}
