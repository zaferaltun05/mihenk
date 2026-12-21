using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using WinDoctor.Core.Analysis;
using WinDoctor.Core.Models;

namespace Mihenk.App.Windows;

public static class WindowsScanner
{
    public static SystemObservations ScanAll()
    {
        // The probes are independent and mostly wait on disk or WMI, so they run side by side.
        var diskTask = Task.Run(CollectDisks);
        var tempTask = Task.Run(() => HealthEvaluator.InspectTempDirectory(Path.GetTempPath(), TimeSpan.FromHours(24)));
        var eventTask = Task.Run(CountRecentCriticalEvents);
        var driverTask = Task.Run(CollectDriverIssues);
        var serviceTask = Task.Run(CollectCoreServices);
        var (startup, startState) = CollectStartup();
        var (pendingReboot, rebootState) = CheckPendingReboot();
        Task.WaitAll(diskTask, tempTask, eventTask, driverTask, serviceTask);
        var (disks, temp) = (diskTask.Result, tempTask.Result);
        var (critEvents, evState) = eventTask.Result;
        var (drivers, drvState) = driverTask.Result;
        var (services, svcState) = serviceTask.Result;

        return new SystemObservations
        {
            ScannedAtUtc = DateTimeOffset.UtcNow,
            OsVersion = RuntimeInformation.OSDescription,
            Disks = disks,
            TempFiles = temp,
            StartupItems = startup,
            PendingReboot = pendingReboot,
            CriticalEvents72h = critEvents,
            DriverIssues = drivers,
            CoreServices = services,
            StartupProbeState = startState,
            RebootProbeState = rebootState,
            EventLogProbeState = evState,
            DriverProbeState = drvState,
            ServiceProbeState = svcState
        };
    }

    private static List<DiskObservation> CollectDisks()
    {
        string? smartOverall = null;
        try
        {
            using var s = new ManagementObjectSearcher("SELECT Status FROM Win32_DiskDrive");
            foreach (ManagementObject o in s.Get())
            {
                string st = o["Status"]?.ToString() ?? "OK";
                if (!st.Equals("OK", StringComparison.OrdinalIgnoreCase)) { smartOverall = st; break; }
                smartOverall ??= st;
            }
        }
        catch { }

        var list = new List<DiskObservation>();
        foreach (var d in DriveInfo.GetDrives())
        {
            if (!d.IsReady || d.DriveType != DriveType.Fixed) continue;
            list.Add(new DiskObservation(
                d.Name, d.DriveFormat,
                Math.Round(d.TotalSize / 1_073_741_824.0, 1),
                Math.Round(d.AvailableFreeSpace / 1_073_741_824.0, 1),
                smartOverall));
        }
        return list;
    }

    private static (List<StartupEntry> Items, ProbeState State) CollectStartup()
    {
        var list = new List<StartupEntry>();
        bool anySuccess = false, anyDenied = false;
        void ReadKey(RegistryKey root, string path, string scope)
        {
            try
            {
                using var k = root.OpenSubKey(path);
                anySuccess = true;
                if (k is null) return;
                foreach (var name in k.GetValueNames())
                {
                    list.Add(new StartupEntry(name, scope, k.GetValue(name)?.ToString() ?? ""));
                }
            }
            catch (System.Security.SecurityException) { anyDenied = true; }
            catch (UnauthorizedAccessException) { anyDenied = true; }
            catch { }
        }
        ReadKey(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "HKCU");
        ReadKey(Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Run", "HKLM");
        return (list, anySuccess ? ProbeState.Available : (anyDenied ? ProbeState.PermissionDenied : ProbeState.Error));
    }

    private static (bool Pending, ProbeState State) CheckPendingReboot()
    {
        try
        {
            using var k1 = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");
            if (k1 is not null) return (true, ProbeState.Available);
            using var k2 = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired");
            if (k2 is not null) return (true, ProbeState.Available);
            return (false, ProbeState.Available);
        }
        catch (System.Security.SecurityException) { return (false, ProbeState.PermissionDenied); }
        catch (UnauthorizedAccessException) { return (false, ProbeState.PermissionDenied); }
        catch { return (false, ProbeState.Error); }
    }

    private static (int Count, ProbeState State) CountRecentCriticalEvents()
    {
        try
        {
            // The event log service filters: critical (1) and error (2) entries of the last 72 hours.
            var query = new EventLogQuery("System", PathType.LogName,
                "*[System[(Level=1 or Level=2) and TimeCreated[timediff(@SystemTime) <= 259200000]]]");
            int count = 0;
            using var reader = new EventLogReader(query);
            while (reader.ReadEvent() is { } entry) { entry.Dispose(); count++; }
            return (count, ProbeState.Available);
        }
        catch (System.Security.SecurityException) { return (0, ProbeState.PermissionDenied); }
        catch (UnauthorizedAccessException) { return (0, ProbeState.PermissionDenied); }
        catch { return (0, ProbeState.Error); }
    }

    private static (List<DriverIssue> Issues, ProbeState State) CollectDriverIssues()
    {
        var list = new List<DriverIssue>();
        try
        {
            using var s = new ManagementObjectSearcher("SELECT Name, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode != 0");
            foreach (ManagementObject o in s.Get())
            {
                int code = Convert.ToInt32(o["ConfigManagerErrorCode"]);
                string name = o["Name"]?.ToString() ?? "Unknown Device";
                list.Add(new DriverIssue(name, code, $"Device Manager Error {code}"));
            }
            return (list, ProbeState.Available);
        }
        catch (UnauthorizedAccessException) { return (list, ProbeState.PermissionDenied); }
        catch { return (list, ProbeState.Error); }
    }

    private static (List<ServiceObservation> Services, ProbeState State) CollectCoreServices()
    {
        var names = new[] { "wuauserv", "Dnscache", "EventLog", "Spooler", "BITS" };
        var list = new List<ServiceObservation>();
        try
        {
            using var s = new ManagementObjectSearcher("SELECT Name, DisplayName, State, StartMode FROM Win32_Service");
            var map = new Dictionary<string, (string Disp, string State, string Mode)>(StringComparer.OrdinalIgnoreCase);
            foreach (ManagementObject o in s.Get())
            {
                string n = o["Name"]?.ToString() ?? "";
                if (!string.IsNullOrEmpty(n))
                    map[n] = (o["DisplayName"]?.ToString() ?? n, o["State"]?.ToString() ?? "Unknown", o["StartMode"]?.ToString() ?? "");
            }
            foreach (var n in names)
            {
                if (map.TryGetValue(n, out var info))
                    list.Add(new ServiceObservation(n, info.Disp, info.State, info.Mode == "Manual" || StartsLater(n), info.Mode == "Disabled"));
            }
            return (list, list.Count > 0 ? ProbeState.Available : ProbeState.Unavailable);
        }
        catch (UnauthorizedAccessException) { return (list, ProbeState.PermissionDenied); }
        catch { return (list, ProbeState.Error); }
    }

    /// <summary>Trigger-start and delayed services may be stopped at any moment without anything being wrong.</summary>
    private static bool StartsLater(string service)
    {
        using var k = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{service}");
        if (k?.GetValue("DelayedAutostart") is 1) return true;
        using var triggers = k?.OpenSubKey("TriggerInfo");
        return triggers is not null;
    }

    public static (bool Ok, string Message) ExecuteConfirmedFix(string fixId)
    {
        switch (fixId)
        {
            case "clean-temp":
                var res = HealthEvaluator.CleanOldTempFiles(Path.GetTempPath(), TimeSpan.FromHours(24));
                return (true, $"Cleaned {res.DeletedFiles} files ({res.FreedBytes / 1_048_576.0:0.0} MB freed; {res.SkippedLockedFiles} in-use skipped).");
            case "flush-dns":
                using (var p = Process.Start(new ProcessStartInfo("ipconfig.exe", "/flushdns") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!)
                {
                    string outTxt = p.StandardOutput.ReadToEnd().Trim();
                    p.WaitForExit(8000);
                    return (p.ExitCode == 0, outTxt);
                }
            case "restore-point":
                return RunElevated("powershell.exe", "-NoProfile -Command \"Checkpoint-Computer -Description 'Mihenk' -RestorePointType MODIFY_SETTINGS\"");
            case "sfc-scan":
                return RunElevated("cmd.exe", "/k sfc /scannow");
            case "dism-health":
                return RunElevated("cmd.exe", "/k DISM /Online /Cleanup-Image /RestoreHealth");
            default:
                return (false, $"Unknown fix id: {fixId}");
        }
    }

    private static (bool Ok, string Message) RunElevated(string exe, string args)
    {
        try
        {
            Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true, Verb = "runas" });
            return (true, $"Launched elevated process: {exe} {args}");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }
}
