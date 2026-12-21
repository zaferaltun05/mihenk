using System.Diagnostics;
using InternetEvidence.Core.Bridge;
using InternetEvidence.Core.Localization;
using InternetEvidence.Core.Models;
using InternetEvidence.Core.Settings;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;

namespace Mihenk.App;

/// <summary>
/// Main window: hosts the WebView2 UI, the bridge, the tray icon and power handling.
/// The WebView2 control exists only while the window is visible: hiding the window to the tray disposes
/// it, which ends the browser processes (~300 MB). Measuring never depends on the UI.
/// </summary>
internal sealed class MainForm : Form, IHostServices
{
    public const string AppHost = "app.mihenk.invalid";
    private const string ReportHost = "report.mihenk.invalid";

    private readonly AppCore _core;
    private readonly AppPaths _paths;
    private WebView2? _web;
    private Task? _webInit;
    private readonly BridgeDispatcher _bridge;
    private readonly ModuleBridge _modules;
    private readonly TrayController _tray;
    private readonly bool _startHidden;
    private CoreWebView2Environment? _env;
    private bool _exiting;
    private bool _hintShown;

    public MainForm(AppCore core, AppPaths paths, bool startHidden)
    {
        _core = core;
        _paths = paths;
        _startHidden = startHidden;
        Text = "Mihenk";
        // The whole .ico, so Windows picks the layer drawn for each size.
        using (var ico = typeof(MainForm).Assembly.GetManifestResourceStream("app.ico")!) Icon = new Icon(ico);
        // Sizes are in device pixels under PerMonitorV2: scale the logical size for the current DPI.
        MinimumSize = LogicalToDeviceUnits(new Size(760, 520));
        Size = LogicalToDeviceUnits(new Size(1120, 720));
        StartPosition = FormStartPosition.CenterScreen;
        ApplyFrameTheme(core.Settings.Theme.ToString().ToLowerInvariant() switch { "dark" => true, "light" => false, _ => SystemUsesDark() });

        _bridge = new BridgeDispatcher(core, this, Post);
        _modules = new ModuleBridge(this, paths, () => _bridge.ResolvedLanguage == "tr", Post);
        _tray = new TrayController(this, core, () => Strings.For(_bridge.ResolvedLanguage));
        _tray.OpenRequested += (_, view) => ShowFromTray(view);
        _tray.PauseToggled += async (_, paused) => await _core.Monitor.SetPausedAsync(paused);
        _tray.ExitRequested += async (_, _) => await ExitAsync();

        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    public void ShowFromTray(string? view = null)
    {
        var created = _web is null;
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        if (created) _ = EnsureWebViewAsync(view);
        else if (view is not null) _bridge.Emit("app.navigate", new { view });
    }

    protected override void SetVisibleCore(bool value)
    {
        // Started with Windows: create the handle (WebView2, tray) but stay hidden.
        if (_startHidden && !IsHandleCreated)
        {
            CreateHandle();
            value = false;
            OnLoad(EventArgs.Empty);
        }
        base.SetVisibleCore(value);
    }

    private bool _loaded;
    protected override async void OnLoad(EventArgs e)
    {
        if (_loaded) return;
        _loaded = true;
        base.OnLoad(e);
        _tray.Show();
        AutoStart.Sync(_core.Settings.StartWithWindows);
        _core.Monitor.Start();
        if (!_startHidden) await EnsureWebViewAsync(null);
    }

    /// <summary>Creates the UI on demand. Safe to call repeatedly; concurrent calls share one init.</summary>
    private Task EnsureWebViewAsync(string? view)
    {
        if (_web is not null && _webInit is not null) return _webInit;
        _web = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = BackColor };
        Controls.Add(_web);
        return _webInit = InitWebViewAsync(_web, view);
    }

    /// <summary>Disposes the UI; the browser processes exit. Measurement continues unaffected.</summary>
    private void ReleaseWebView()
    {
        if (_web is null) return;
        var web = _web;
        _web = null;
        _webInit = null;
        Controls.Remove(web);
        web.Dispose();
        _ = TrimMemoryAsync();
    }

    /// <summary>
    /// Windows trims the working set of a minimized window but not of a hidden one. Once the UI is
    /// gone, release the UI-related memory the same way; pages the monitor needs fault back in.
    /// </summary>
    private static async Task TrimMemoryAsync()
    {
        await Task.Delay(3000).ConfigureAwait(false); // let the browser processes and finalizers finish
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        NativeMethods.SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, -1, -1);
    }

    private async Task InitWebViewAsync(WebView2 web, string? view)
    {
        try
        {
            _env ??= await CoreWebView2Environment.CreateAsync(null, _paths.WebViewDataDir);
            await web.EnsureCoreWebView2Async(_env);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show(this, "Microsoft Edge WebView2 Runtime is required. Install it from https://go.microsoft.com/fwlink/p/?LinkId=2124703",
                "Mihenk", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        catch (ObjectDisposedException)
        {
            return; // hidden again before it finished loading
        }
        if (web.IsDisposed) return;
        var cw = web.CoreWebView2;
        cw.Settings.AreDevToolsEnabled = false;
        cw.Settings.AreDefaultContextMenusEnabled = false;
        cw.Settings.IsStatusBarEnabled = false;
        cw.Settings.IsZoomControlEnabled = false;
        cw.Settings.IsNonClientRegionSupportEnabled = true; // app-region: drag in the page title bar
        cw.Settings.AreBrowserAcceleratorKeysEnabled = false;
        cw.Settings.IsGeneralAutofillEnabled = false;
        cw.Settings.IsPasswordAutosaveEnabled = false;
        cw.SetVirtualHostNameToFolderMapping(AppHost, Path.Combine(AppContext.BaseDirectory, "wwwroot"), CoreWebView2HostResourceAccessKind.Deny);
        cw.ProcessFailed += (_, a) => CrashLog.Write("webview", $"{a.ProcessFailedKind}: {a.Reason}, exit {a.ExitCode}");
        cw.NewWindowRequested += (_, a) => a.Handled = true;
        cw.NavigationStarting += (_, a) =>
        {
            if (!a.Uri.StartsWith($"https://{AppHost}/", StringComparison.OrdinalIgnoreCase)) a.Cancel = true;
        };
        cw.WebMessageReceived += (_, a) =>
        {
            var json = a.WebMessageAsJson;
            if (TryWindowCommand(json)) return;
            _ = Task.Run(async () => { if (!await _modules.TryHandleAsync(json)) await _bridge.HandleAsync(json); });
        };
        cw.Navigate($"https://{AppHost}/index.html" + (view is null ? "" : $"#/{Uri.EscapeDataString(view)}"));
    }

    // ---- window frame --------------------------------------------------------------------------
    // The page draws the title bar. The native side borders stay, so resizing, snapping and the shadow
    // are still handled by Windows.

    private bool TryWindowCommand(string json)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object || !doc.RootElement.TryGetProperty("window", out var command)) return false;
        switch (command.GetString())
        {
            case "minimize": WindowState = FormWindowState.Minimized; break;
            case "maximize": WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized; break;
            case "close": BeginInvoke(Close); break;
            case "resizeTop":
                NativeMethods.ReleaseCapture();
                NativeMethods.PostMessage(Handle, 0xA1 /* WM_NCLBUTTONDOWN */, 12 /* HTTOP */, 0);
                break;
            case "dark": ApplyFrameTheme(true); break;
            case "light": ApplyFrameTheme(false); break;
            case "state": PostWindowState(); break;
        }
        return true;
    }

    private void PostWindowState() => _bridge.Emit("window.state", new { maximized = WindowState == FormWindowState.Maximized });

    private void ApplyFrameTheme(bool dark)
    {
        BackColor = dark ? Color.FromArgb(0x22, 0x22, 0x26) : Color.FromArgb(0xF7, 0xF7, 0xF8);
        if (_web is not null) _web.DefaultBackgroundColor = BackColor;
        _dark = dark;
        if (IsHandleCreated) SetDarkFrame();
    }

    private bool _dark;
    private void SetDarkFrame()
    {
        var value = _dark ? 1 : 0;
        _ = NativeMethods.DwmSetWindowAttribute(Handle, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE */, ref value, sizeof(int));
    }

    private static bool SystemUsesDark() =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SetDarkFrame();
    }

    private FormWindowState _lastState;
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (_lastState == WindowState || _bridge is null) return;
        _lastState = WindowState;
        PostWindowState();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x83 /* WM_NCCALCSIZE */ && m.WParam != 0)
        {
            var top = System.Runtime.InteropServices.Marshal.ReadInt32(m.LParam, 4);
            base.WndProc(ref m);
            // A maximized window reaches past the screen edge by its frame; keep the page inside.
            var inset = NativeMethods.IsZoomed(Handle)
                ? NativeMethods.GetSystemMetricsForDpi(33 /* SM_CYSIZEFRAME */, (uint)DeviceDpi) + NativeMethods.GetSystemMetricsForDpi(92 /* SM_CXPADDEDBORDER */, (uint)DeviceDpi)
                : 1;
            System.Runtime.InteropServices.Marshal.WriteInt32(m.LParam, 4, top + inset);
            return;
        }
        base.WndProc(ref m);
    }

    private void Post(string json)
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(() => Post(json)); } catch (InvalidOperationException) { }
            return;
        }
        // No UI: nothing to deliver. The page reloads full state from the bridge when it is created.
        try { _web?.CoreWebView2?.PostWebMessageAsJson(json); } catch (ObjectDisposedException) { }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_exiting && e.CloseReason == CloseReason.UserClosing && _core.Settings.CloseToTray)
        {
            e.Cancel = true;
            Hide();
            ReleaseWebView();
            if (!_hintShown)
            {
                _hintShown = true;
                _tray.Notify(Strings.For(_bridge.ResolvedLanguage)["app.name"], Strings.For(_bridge.ResolvedLanguage)["notify.stillRunning"]);
            }
            return;
        }
        if (!_exiting)
        {
            e.Cancel = true;
            _ = ExitAsync();
            return;
        }
        base.OnFormClosing(e);
    }

    public async Task ExitAsync()
    {
        if (_exiting) return;
        _exiting = true;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        try { await _core.Monitor.StopAsync(); }
        catch (Exception ex) { Trace.TraceError($"Stop failed: {ex}"); }
        _tray.Dispose();
        Close();
    }

    private async void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) await _core.Monitor.SuspendAsync();
        else if (e.Mode == PowerModes.Resume) await _core.Monitor.ResumeAsync();
    }

    // ---- IHostServices -------------------------------------------------------------------------

    public string AppVersion { get; } = typeof(MainForm).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";
    public string OsVersion => $"{System.Runtime.InteropServices.RuntimeInformation.OSDescription} ({Environment.OSVersion.Version.Build})";
    public string WebView2Version
    {
        get
        {
            try { return CoreWebView2Environment.GetAvailableBrowserVersionString(); }
            catch (WebView2RuntimeNotFoundException) { return "—"; }
        }
    }
    public bool Portable => _paths.Portable;
    public string DataDir => _paths.DataDir;
    public string RepositoryUrl => Program.RepositoryUrl;

    /// <summary>
    /// End-to-end test hook: when IE_E2E_EXPORT_DIR is set, exports are written there without a dialog.
    /// It only changes where a file the user asked for is saved, never what is exported.
    /// </summary>
    private static readonly string? E2eExportDir = Environment.GetEnvironmentVariable("IE_E2E_EXPORT_DIR");

    public Task<string?> PickSavePathAsync(string defaultFileName, string extension) => OnUi(() =>
    {
        if (!string.IsNullOrEmpty(E2eExportDir))
        {
            Directory.CreateDirectory(E2eExportDir);
            return Path.Combine(E2eExportDir, defaultFileName);
        }
        using var dlg = new SaveFileDialog
        {
            FileName = defaultFileName,
            DefaultExt = extension,
            AddExtension = true,
            OverwritePrompt = true,
            Filter = extension == "pdf" ? "PDF (*.pdf)|*.pdf" : "CSV (*.csv)|*.csv",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        return dlg.ShowDialog(this) == DialogResult.OK ? dlg.FileName : null;
    });

    public Task PrintPdfAsync(string html, string path) => OnUiAsync(async () =>
    {
        if (_env is null) throw new InvalidOperationException("WebView2 is not ready");
        var dir = Path.Combine(_paths.DataDir, "report-tmp");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "report.html");
        await File.WriteAllTextAsync(file, html);

        var controller = await _env.CreateCoreWebView2ControllerAsync(Handle);
        try
        {
            controller.IsVisible = false;
            var cw = controller.CoreWebView2;
            cw.Settings.IsScriptEnabled = false;
            cw.SetVirtualHostNameToFolderMapping(ReportHost, dir, CoreWebView2HostResourceAccessKind.Deny);
            var loaded = new TaskCompletionSource<bool>();
            cw.NavigationCompleted += (_, a) => loaded.TrySetResult(a.IsSuccess);
            cw.Navigate($"https://{ReportHost}/report.html");
            if (!await loaded.Task) throw new IOException("Could not render the report");

            var settings = _env.CreatePrintSettings();
            settings.Orientation = CoreWebView2PrintOrientation.Portrait;
            settings.PageWidth = 8.27;
            settings.PageHeight = 11.69;
            settings.MarginTop = settings.MarginBottom = settings.MarginLeft = settings.MarginRight = 0;
            settings.ShouldPrintBackgrounds = true;
            settings.ShouldPrintHeaderAndFooter = false;
            if (!await cw.PrintToPdfAsync(path, settings)) throw new IOException("Could not write the PDF file");
        }
        finally
        {
            controller.Close();
            try { File.Delete(file); } catch (IOException) { }
        }
    });

    public void ShowInFolder(string path) => Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false });
    public void OpenFolder(string path) => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = false });

    public void OpenUrl(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps)
            Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true });
    }

    public void SetStartWithWindows(bool enabled) => AutoStart.Set(enabled);

    public void SettingsApplied(AppSettings settings) => _ = OnUi(() =>
    {
        _tray.Refresh();
        return true;
    });

    internal Task<T> OnUi<T>(Func<T> f)
    {
        if (!InvokeRequired) return Task.FromResult(f());
        var tcs = new TaskCompletionSource<T>();
        BeginInvoke(() =>
        {
            try { tcs.SetResult(f()); }
            catch (Exception ex) { tcs.SetException(ex); }
        });
        return tcs.Task;
    }

    private Task OnUiAsync(Func<Task> f)
    {
        var tcs = new TaskCompletionSource();
        BeginInvoke(async () =>
        {
            try { await f(); tcs.SetResult(); }
            catch (Exception ex) { tcs.SetException(ex); }
        });
        return tcs.Task;
    }
}

internal static class NativeMethods
{
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    internal static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    internal static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    internal static extern bool IsZoomed(IntPtr window);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    internal static extern bool ReleaseCapture();
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    internal static extern bool PostMessage(IntPtr window, int message, nint wParam, nint lParam);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    internal static extern bool SetProcessWorkingSetSize(IntPtr process, nint minimumWorkingSetSize, nint maximumWorkingSetSize);
}
