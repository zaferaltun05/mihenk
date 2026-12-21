using InternetEvidence.Core.Bridge;
using InternetEvidence.Core.Localization;
using InternetEvidence.Core.Models;

namespace Mihenk.App;

/// <summary>Notification-area icon: live state (colour + shape + tooltip), menu and outage notifications.</summary>
internal sealed class TrayController : IDisposable
{
    private readonly Control _ui;
    private readonly AppCore _core;
    private readonly Func<Strings> _strings;
    private readonly NotifyIcon _icon = new();
    private readonly ContextMenuStrip _menu = new();
    private readonly Dictionary<TrayGlyph, Icon> _icons = [];
    private TrayGlyph? _glyph;
    private LiveStatus _last = new();

    public event EventHandler<string?>? OpenRequested;
    public event EventHandler<bool>? PauseToggled;
    public event EventHandler? ExitRequested;

    public TrayController(Control ui, AppCore core, Func<Strings> strings)
    {
        _ui = ui;
        _core = core;
        _strings = strings;
        _icon.ContextMenuStrip = _menu;
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) OpenRequested?.Invoke(this, null); };
        _icon.BalloonTipClicked += (_, _) => OpenRequested?.Invoke(this, "outages");
        _menu.Opening += (_, _) => BuildMenu();

        core.Monitor.StatusChanged += s => OnUi(() => Update(s));
        core.Monitor.OutageStarted += o => OnUi(() => NotifyOutage(o, started: true));
        core.Monitor.OutageEnded += o => OnUi(() => NotifyOutage(o, started: false));
    }

    public void Show()
    {
        Update(_core.Monitor.Status);
        _icon.Visible = true;
    }

    public void Refresh() => Update(_last);

    public void Notify(string title, string text) => _icon.ShowBalloonTip(5000, title, text, ToolTipIcon.Info);

    private void BuildMenu()
    {
        var s = _strings();
        _menu.Items.Clear();
        _menu.Items.Add(s["tray.open"], null, (_, _) => OpenRequested?.Invoke(this, null)).Font = new Font(_menu.Font, FontStyle.Bold);
        var paused = _core.Monitor.Paused;
        _menu.Items.Add(paused ? s["tray.resume"] : s["tray.pause"], null, (_, _) => PauseToggled?.Invoke(this, !paused));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(s["tray.exit"], null, (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty));
    }

    private void Update(LiveStatus status)
    {
        _last = status;
        var glyph = status.Paused ? TrayGlyph.Paused
            : status.Ts is null ? TrayGlyph.Unknown
            : status.State switch
            {
                ConnectionState.Online => TrayGlyph.Online,
                ConnectionState.Degraded or ConnectionState.DnsDown => TrayGlyph.Degraded,
                ConnectionState.InternetDown or ConnectionState.LocalDown or ConnectionState.NoNetwork => TrayGlyph.Down,
                _ => TrayGlyph.Unknown,
            };
        if (glyph != _glyph)
        {
            _glyph = glyph;
            _icon.Icon = IconFor(glyph);
        }
        _icon.Text = Truncate(Tooltip(status), 127);
    }

    private string Tooltip(LiveStatus st)
    {
        var s = _strings();
        if (st.Paused) return $"{s["app.name"]} — {s["tray.paused"]}";
        if (st.Ts is null) return $"{s["app.name"]} — {s["tray.starting"]}";
        var text = $"{s["app.name"]} — {s["state." + InternetEvidence.Core.Storage.Codes.ToCode(st.State)]}";
        var internetIds = _core.Monitor.ListTargets().Where(t => t.Role == TargetRole.Internet).Select(t => t.Id).ToHashSet();
        var rtts = st.Targets.Where(t => internetIds.Contains(t.TargetId) && t.RttMs is not null).Select(t => t.RttMs!.Value).ToList();
        if (rtts.Count > 0) text += $" · {rtts.Average():0} ms";
        if (st.CurrentOutage is { } o) text += $" · {s.Duration(o.DurationMs)}";
        return text;
    }

    private void NotifyOutage(Outage o, bool started)
    {
        if (!_core.Settings.NotifyOutages) return;
        var s = _strings();
        var kind = InternetEvidence.Core.Storage.Codes.ToCode(o.Kind);
        if (started)
            _icon.ShowBalloonTip(8000, s["notify.outage.start.title"], $"{s["outage." + kind]}. {s["outage.detail." + kind]}", ToolTipIcon.Warning);
        else if (o.EndConfirmed)
            _icon.ShowBalloonTip(8000, s["notify.outage.end.title"], s.Format("notify.outage.end.body", s.Duration(o.DurationMs)), ToolTipIcon.Info);
    }

    private Icon IconFor(TrayGlyph g)
    {
        if (_icons.TryGetValue(g, out var icon)) return icon;
        var size = SystemInformation.SmallIconSize.Width;
        using var bmp = IconRenderer.DrawTray(g, size);
        return _icons[g] = IconRenderer.ToIcon(bmp);
    }

    private void OnUi(Action a)
    {
        if (_ui.IsDisposed || !_ui.IsHandleCreated) return;
        try { _ui.BeginInvoke(a); } catch (InvalidOperationException) { }
    }

    private static string Truncate(string v, int max) => v.Length <= max ? v : v[..(max - 1)] + "…";

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
        foreach (var i in _icons.Values) i.Dispose();
    }
}
