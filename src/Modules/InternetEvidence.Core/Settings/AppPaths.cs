namespace InternetEvidence.Core.Settings;

/// <summary>
/// Resolves where data is stored. Portable mode: a file named <c>portable.txt</c> next to the
/// executable → data lives in <c>&lt;exe dir&gt;\data</c>. Otherwise %LOCALAPPDATA%\InternetEvidence.
/// </summary>
public sealed class AppPaths
{
    public const string PortableMarker = "portable.txt";
    public const string AppFolderName = "Mihenk";
    public const string DatabaseFileName = "mihenk.db";

    public bool Portable { get; }
    public string DataDir { get; }
    public string DatabasePath => Path.Combine(DataDir, DatabaseFileName);
    public string WebViewDataDir => Path.Combine(DataDir, "webview");
    public string LogDir => Path.Combine(DataDir, "logs");

    public AppPaths(string exeDir, string localAppData)
    {
        Portable = File.Exists(Path.Combine(exeDir, PortableMarker));
        DataDir = Portable ? Path.Combine(exeDir, "data") : Path.Combine(localAppData, AppFolderName);
    }

    public static AppPaths ForCurrentProcess() =>
        new(AppContext.BaseDirectory, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    public void EnsureCreated()
    {
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(LogDir);
    }
}
