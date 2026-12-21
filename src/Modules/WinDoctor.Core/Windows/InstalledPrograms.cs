using System.Runtime.Versioning;
using Microsoft.Win32;

namespace WinDoctor.Core.Windows;

/// <param name="SizeBytes">Null when the installer did not record a size.</param>
/// <param name="Command">The program's own uninstaller, exactly as it will be started; null when it offers none.</param>
public sealed record InstalledProgram(string Id, string Name, string? Version, string? Publisher, long? SizeBytes, string? InstalledOn, string? Command);

/// <summary>Programs from the Uninstall registry keys. Reads only; removing is left to each program's own uninstaller.</summary>
[SupportedOSPlatform("windows")]
public static class InstalledPrograms
{
    private const string Uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string Uninstall32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

    public static IReadOnlyList<InstalledProgram> Read(RegistryKey user, RegistryKey machine, string systemFolder)
    {
        var list = new List<InstalledProgram>();
        foreach (var (root, path, place) in new[] { (machine, Uninstall, "machine"), (machine, Uninstall32, "machine32"), (user, Uninstall, "user") })
        {
            using var key = root.OpenSubKey(path);
            foreach (var sub in key?.GetSubKeyNames() ?? [])
            {
                using var k = key!.OpenSubKey(sub);
                if (k is not null && Entry(k, $"{place}|{sub}", sub, systemFolder) is { } p) list.Add(p);
            }
        }
        // Some installers register the same program in both registry views.
        return [.. list.DistinctBy(p => (p.Name, p.Version, p.Command)).OrderByDescending(p => p.SizeBytes ?? -1).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    private static InstalledProgram? Entry(RegistryKey k, string id, string key, string systemFolder)
    {
        string? Text(string n) => k.GetValue(n)?.ToString()?.Trim() is { Length: > 0 } s ? s : null;
        bool Set(string n) => k.GetValue(n) is int and not 0;

        // The same entries Windows leaves out of its own list: components and updates of other programs.
        if (Text("DisplayName") is not { } name || Set("SystemComponent") || Text("ParentKeyName") is not null
            || Text("ReleaseType") is "Update" or "Hotfix" or "Security Update" or "ServicePack") return null;

        var command = Set("WindowsInstaller") && Guid.TryParse(key, out _) ? $"\"{Path.Combine(systemFolder, "msiexec.exe")}\" /X{key}" : Text("UninstallString");
        var date = DateOnly.TryParseExact(Text("InstallDate"), "yyyyMMdd", out var d) ? d.ToString("yyyy-MM-dd") : null;
        return new(id, name, Text("DisplayVersion"), Text("Publisher"), k.GetValue("EstimatedSize") is int kb and > 0 ? (uint)kb * 1024L : null, date, Set("NoRemove") ? null : command);
    }
}
