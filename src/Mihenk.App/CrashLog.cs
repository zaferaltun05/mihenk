using System.Diagnostics;
using System.Text;

namespace Mihenk.App;

/// <summary>Writes unexpected errors to logs\crash.log in the data folder. The file stays on this computer.</summary>
internal static class CrashLog
{
    private const long Limit = 1_000_000;
    private static readonly Lock Gate = new();
    private static string _path = "";

    public static void Start(string logDir)
    {
        _path = Path.Combine(logDir, "crash.log");
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            Write("window", e.Exception);
            MessageBox.Show($"Beklenmeyen bir hata oluştu ve çökme kaydına yazıldı.\nAn unexpected error was written to the crash log.\n\n{e.Exception.Message}", "Mihenk", MessageBoxButtons.OK, MessageBoxIcon.Error);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Write("fatal", e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) => Write("background", e.Exception);
    }

    public static void Write(string kind, object error)
    {
        try
        {
            lock (Gate)
            {
                if (File.Exists(_path) && new FileInfo(_path).Length > Limit) File.Move(_path, _path + ".old", overwrite: true);
                File.AppendAllText(_path, $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}] Mihenk {Application.ProductVersion.Split('+')[0]}, {kind}\n{error}\n\n", Encoding.UTF8);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trace.TraceError($"Crash log failed: {e.Message}"); }
    }

    public static object Info() => new { last = File.Exists(_path) ? File.GetLastWriteTimeUtc(_path) : (DateTime?)null };

    public static object Open()
    {
        if (File.Exists(_path)) Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "notepad.exe"), $"\"{_path}\""));
        return new { };
    }
}
