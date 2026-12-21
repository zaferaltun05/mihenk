using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using InternetEvidence.Core.Bridge;
using InternetEvidence.Core.Settings;

namespace Mihenk.App;

internal static class Program
{
    /// <summary>Public source repository; empty until the project is published (the UI hides the link then).</summary>
    public const string RepositoryUrl = "https://github.com/zaferaltun05/mihenk";

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--generate-icons")
        {
            IconRenderer.GenerateAssets(args[1]);
            return 0;
        }

        var paths = AppPaths.ForCurrentProcess();
        paths.EnsureCreated();
        Trace.Listeners.Add(new TextWriterTraceListener(Path.Combine(paths.LogDir, "app.log")) { TraceOutputOptions = TraceOptions.DateTime });
        Trace.AutoFlush = true;

        CrashLog.Start(paths.LogDir);

        // One instance per data folder; a second launch brings the running window to the front.
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(paths.DataDir.ToLowerInvariant())))[..16];
        using var mutex = new Mutex(true, $"Local\\Mihenk-{id}", out var first);
        using var activate = new EventWaitHandle(false, EventResetMode.AutoReset, $"Local\\Mihenk-activate-{id}");
        if (!first)
        {
            activate.Set();
            return 0;
        }

        ApplicationConfiguration.Initialize();
        AppCore core;
        try
        {
            core = new AppCore(paths.DatabasePath);
        }
        catch (Exception ex)
        {
            Trace.TraceError($"Startup failed: {ex}");
            MessageBox.Show($"Mihenk could not open its database:\n{ex.Message}", "Mihenk", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }

        var minimized = args.Contains(AutoStart.MinimizedArg) && core.Settings.StartMinimized;
        using var form = new MainForm(core, paths, minimized);

        var listener = new Thread(() =>
        {
            while (activate.WaitOne())
            {
                if (form.IsDisposed) return;
                try { form.BeginInvoke(() => form.ShowFromTray()); } catch (InvalidOperationException) { return; }
            }
        }) { IsBackground = true, Name = "activation" };
        listener.Start();

        Application.Run(form);
        core.DisposeAsync().AsTask().GetAwaiter().GetResult();
        return 0;
    }
}
