using System.Net;
using System.Text.Json;
using InternetEvidence.Core.Bridge;
using InternetEvidence.Core.Models;
using InternetEvidence.Core.Probes;
using InternetEvidence.Core.Settings;

namespace InternetEvidence.Core.Tests;

public class BridgeDispatcherTests : IAsyncLifetime
{
    private sealed class FakeHost : IHostServices
    {
        public string? NextSavePath;
        public List<string> Calls = [];
        public string AppVersion => "1.2.3";
        public string OsVersion => "Windows (test)";
        public string WebView2Version => "test";
        public bool Portable => false;
        public string DataDir => @"C:\data";
        public string RepositoryUrl => "";
        public Task<string?> PickSavePathAsync(string name, string ext) { Calls.Add($"pick {name}"); return Task.FromResult(NextSavePath); }
        public Task PrintPdfAsync(string html, string path) { Calls.Add("print"); File.WriteAllText(path, html); return Task.CompletedTask; }
        public void ShowInFolder(string path) => Calls.Add($"show {path}");
        public void OpenFolder(string path) => Calls.Add($"open {path}");
        public void OpenUrl(string url) => Calls.Add($"url {url}");
        public void SetStartWithWindows(bool enabled) => Calls.Add($"autostart {enabled}");
        public void SettingsApplied(AppSettings settings) => Calls.Add("applied");
    }

    private sealed class Up : IPinger, IDnsTransport, INetworkInfo
    {
        public Task<PingOutcome> PingAsync(IPAddress a, int t, CancellationToken ct) => Task.FromResult(new PingOutcome(true, 10, null));
        public Task<DnsOutcome> QueryAsync(IPEndPoint s, byte[] q, int t, CancellationToken ct)
        {
            var r = (byte[])q.Clone(); r[2] = 0x81; r[3] = 0x80;
            return Task.FromResult(new DnsOutcome(r, 12, null));
        }
        public NetworkSnapshot GetSnapshot() => new(true, IPAddress.Parse("192.168.1.1"), [IPAddress.Parse("192.168.1.1")]);
    }

    private readonly TempDb _t = new();
    private readonly FakeHost _host = new();
    private readonly List<JsonElement> _out = [];
    private readonly string _dir = Directory.CreateTempSubdirectory("ie-bridge-").FullName;
    private AppCore _core = null!;
    private BridgeDispatcher _d = null!;
    private long _now = 1_000_000;
    private int _id;

    public async Task InitializeAsync()
    {
        var up = new Up();
        _core = new AppCore(_t.Db.Path, () => _now, up, up, up);
        _d = new BridgeDispatcher(_core, _host, json => { lock (_out) _out.Add(JsonDocument.Parse(json).RootElement.Clone()); });
        for (var i = 0; i < 3; i++) { await _core.Monitor.RunCycleAsync(_now); _now += 5000; }
    }

    public async Task DisposeAsync()
    {
        await _core.DisposeAsync();
        _t.Dispose();
        Directory.Delete(_dir, true);
    }

    private async Task<JsonElement> Call(string method, object? @params = null)
    {
        var id = $"r{++_id}";
        await _d.HandleAsync(JsonSerializer.Serialize(new { type = "request", id, method, @params = @params ?? new { } }));
        lock (_out) return _out.Last(e => e.GetProperty("type").GetString() == "response" && e.GetProperty("id").GetString() == id);
    }

    private static JsonElement Ok(JsonElement r)
    {
        Assert.True(r.GetProperty("ok").GetBoolean(), r.ToString());
        return r.GetProperty("result");
    }

    private static (string Code, string? Field) Err(JsonElement r)
    {
        Assert.False(r.GetProperty("ok").GetBoolean());
        var e = r.GetProperty("error");
        return (e.GetProperty("code").GetString()!, e.GetProperty("field").GetString());
    }

    [Fact]
    public async Task App_info_and_status_follow_the_contract()
    {
        var info = Ok(await Call("app.getInfo"));
        Assert.Equal("1.2.3", info.GetProperty("version").GetString());
        Assert.Contains(info.GetProperty("resolvedLanguage").GetString(), new[] { "en", "tr" });

        var st = Ok(await Call("monitor.getStatus"));
        Assert.Equal("online", st.GetProperty("state").GetString());
        Assert.Equal("ok", st.GetProperty("gateway").GetProperty("status").GetString());
        Assert.Equal(7, st.GetProperty("targets").GetArrayLength());
        Assert.True(st.GetProperty("currentOutage").ValueKind == JsonValueKind.Null);
    }

    [Fact]
    public async Task Settings_update_validates_persists_and_emits()
    {
        Assert.Equal(("invalid_params", "timeoutMs"), Err(await Call("settings.update", new { patch = new { timeoutMs = 9999 } })));
        var s = Ok(await Call("settings.update", new { patch = new { theme = "dark", startWithWindows = true } }));
        Assert.Equal("dark", s.GetProperty("theme").GetString());
        Assert.Contains("autostart True", _host.Calls);
        Assert.Equal(Theme.Dark, _core.SettingsStore.Load().Theme);
        lock (_out) Assert.Contains(_out, e => e.GetProperty("type").GetString() == "event" && e.GetProperty("name").GetString() == "settings.changed");
    }

    [Fact]
    public async Task Targets_crud_and_errors()
    {
        var t = Ok(await Call("targets.add", new { kind = "icmp", label = "Mine", host = "203.0.113.7" }));
        var id = t.GetProperty("id").GetInt64();
        Assert.Equal("internet", t.GetProperty("role").GetString());
        Assert.Equal(("invalid_params", "host"), Err(await Call("targets.add", new { kind = "icmp", label = "x", host = "bad host" })));
        Assert.Equal(("invalid_params", "kind"), Err(await Call("targets.add", new { kind = "telnet", label = "x", host = "1.1.1.1" })));
        Assert.Equal("not_allowed", Err(await Call("targets.remove", new { id = 1 })).Code);
        Assert.False(Ok(await Call("targets.update", new { id, patch = new { enabled = false } })).GetProperty("enabled").GetBoolean());
        Ok(await Call("targets.remove", new { id }));
        Assert.Equal("not_found", Err(await Call("targets.remove", new { id })).Code);
    }

    [Fact]
    public async Task Stats_outages_gaps_and_usage()
    {
        var sum = Ok(await Call("stats.summary", new { from = 0, to = _now }));
        Assert.Equal(100, sum.GetProperty("uptimePct").GetDouble());
        Assert.Equal(15000, sum.GetProperty("measuredMs").GetInt64());

        var series = Ok(await Call("stats.series", new { from = 0, to = _now, bucketSec = 60, targetIds = new[] { 2 } }));
        Assert.Single(series.GetProperty("series").EnumerateArray());
        Assert.Equal(("invalid_params", "bucketSec"), Err(await Call("stats.series", new { from = 0, to = _now, bucketSec = 61 })));
        Assert.Equal(("invalid_params", "to"), Err(await Call("stats.series", new { from = 10, to = 5, bucketSec = 60 })));

        Assert.Equal(0, Ok(await Call("outages.list", new { from = 0, to = _now })).GetProperty("total").GetInt32());
        Assert.Equal(0, Ok(await Call("gaps.list", new { from = 0, to = _now })).GetArrayLength());
        Assert.Equal(21, Ok(await Call("history.getUsage")).GetProperty("sampleCount").GetInt64());
    }

    [Fact]
    public async Task Exports_respect_cancel_and_only_exported_paths_can_be_shown()
    {
        _host.NextSavePath = null;
        Assert.False(Ok(await Call("reports.exportCsv", new { from = 0, to = _now, dataset = "samples" })).GetProperty("saved").GetBoolean());

        var csv = Path.Combine(_dir, "a.csv");
        _host.NextSavePath = csv;
        Assert.Equal(csv, Ok(await Call("reports.exportCsv", new { from = 0, to = _now, dataset = "outages" })).GetProperty("path").GetString());
        Assert.True(File.Exists(csv));

        var pdf = Path.Combine(_dir, "r.pdf");
        _host.NextSavePath = pdf;
        Ok(await Call("reports.exportPdf", new { from = 0, to = _now, language = "tr" }));
        Assert.Contains("İnternet Bağlantı Raporu", File.ReadAllText(pdf));

        Ok(await Call("app.showInFolder", new { path = csv }));
        Assert.Equal("not_allowed", Err(await Call("app.showInFolder", new { path = @"C:\Windows\win.ini" })).Code);
        Assert.Equal(("invalid_params", "dataset"), Err(await Call("reports.exportCsv", new { from = 0, to = _now, dataset = "x" })));
    }

    [Fact]
    public async Task History_delete_requires_explicit_before_and_pause_works()
    {
        Assert.Equal("before", Err(await Call("history.delete", new { })).Field);
        var r = Ok(await Call("history.delete", new { before = (long?)null }));
        Assert.Equal(21, r.GetProperty("deletedSamples").GetInt64());
        Assert.True(Ok(await Call("monitor.setPaused", new { paused = true })).GetProperty("paused").GetBoolean());
        Assert.Equal("not_found", Err(await Call("nope.method")).Code);
    }

    [Fact]
    public async Task Malformed_messages_are_ignored_or_answered_with_errors()
    {
        await _d.HandleAsync("not json");
        await _d.HandleAsync("{\"type\":\"event\"}");
        lock (_out) Assert.DoesNotContain(_out, e => e.GetProperty("type").GetString() == "response");
        Assert.Equal(("invalid_params", "paused"), Err(await Call("monitor.setPaused", new { paused = "yes" })));
    }
}
