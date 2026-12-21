using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;
using WinDoctor.Core.Windows;

namespace Mihenk.App.Windows;

/// <summary>The startup list of this computer. Changes to machine-wide items ask for permission once per change.</summary>
internal static class StartupPrograms
{
    public static IReadOnlyList<StartupItem> Read() => With(s => s.Read());

    /// <summary>Switches one item and returns what Windows has stored afterwards.</summary>
    public static object Set(string id, bool enabled)
    {
        var item = Read().FirstOrDefault(i => i.Id == id) ?? throw new InvalidOperationException("The entry is no longer there.");
        var refused = false;
        if (item.MachineWide)
        {
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "reg.exe"), With(s => s.ElevatedArguments(item, enabled, DateTime.UtcNow)))
            {
                UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Environment.SystemDirectory,
            };
            try
            {
                using var p = Process.Start(info);
                p?.WaitForExit(15000);
            }
            catch (Win32Exception e) when (e.NativeErrorCode == 1223) { refused = true; }
        }
        else With(s => { s.SetForUser(item, enabled, DateTime.UtcNow); return 0; });
        var now = Read().FirstOrDefault(i => i.Id == id);
        return new { enabled = now?.Enabled ?? item.Enabled, refused };
    }

    private static T With<T>(Func<StartupStore, T> use)
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        return use(new StartupStore(Registry.CurrentUser, machine, Environment.GetFolderPath(Environment.SpecialFolder.Startup),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), Describe, ShortcutTarget));
    }

    private static ProgramInfo? Describe(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            var v = FileVersionInfo.GetVersionInfo(file);
            return new(v.FileDescription, v.CompanyName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static string? ShortcutTarget(string link)
    {
        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            return shell.CreateShortcut(link).TargetPath as string;
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or ArgumentNullException) { return null; }
    }
}
