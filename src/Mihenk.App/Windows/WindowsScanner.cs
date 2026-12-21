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
        var eventTask = Task.Run(CollectErrors);
        var updateTask = Task.Run(CollectUpdateFailures);
        var driveTask = Task.Run(CollectDrives);
        var startupTask = Task.Run(CollectStartup);
        var driverTask = Task.Run(CollectDriverIssues);
        var serviceTask = Task.Run(CollectCoreServices);
        var (pendingReboot, rebootState) = CheckPendingReboot();
        Task.WaitAll(diskTask, tempTask, eventTask, driverTask, serviceTask, updateTask, driveTask, startupTask);
        var (startup, startState) = startupTask.Result;
        var (updates, updateState) = updateTask.Result;
        var (disks, temp) = (diskTask.Result, tempTask.Result);
        var (events, evState) = eventTask.Result;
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
            CriticalEvents72h = events.Sum(e => e.Count),
            EventGroups = events,
            UpdateFailures = updates,
            UpdateLogProbeState = updateState,
            Drives = driveTask.Result,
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
        var list = new List<DiskObservation>();
        foreach (var d in DriveInfo.GetDrives())
        {
            if (!d.IsReady || d.DriveType != DriveType.Fixed) continue;
            list.Add(new DiskObservation(
                d.Name, d.DriveFormat,
                Math.Round(d.TotalSize / 1_073_741_824.0, 1),
                Math.Round(d.AvailableFreeSpace / 1_073_741_824.0, 1),
                null));
        }
        return list;
    }

    /// <summary>Windows Storage first; the older drive class only where that is missing. Empty means unreadable.</summary>
    private static IReadOnlyList<PhysicalDrive> CollectDrives()
    {
        try
        {
            using var s = new ManagementObjectSearcher(@"root\Microsoft\Windows\Storage", "SELECT FriendlyName, HealthStatus FROM MSFT_PhysicalDisk");
            var drives = s.Get().Cast<ManagementObject>().Select(o => new PhysicalDrive(o["FriendlyName"]?.ToString()?.Trim() ?? "?", Convert.ToInt32(o["HealthStatus"] ?? 5) switch
            {
                0 => DriveHealth.Healthy, 1 => DriveHealth.Warning, 2 => DriveHealth.Unhealthy, _ => DriveHealth.Unknown,
            })).ToList();
            if (drives.Count > 0) return drives;
        }
        catch (Exception e) when (e is ManagementException or UnauthorizedAccessException or COMException) { }
        try
        {
            using var s = new ManagementObjectSearcher("SELECT Model, Status FROM Win32_DiskDrive");
            return s.Get().Cast<ManagementObject>().Select(o => new PhysicalDrive(o["Model"]?.ToString()?.Trim() ?? "?", o["Status"]?.ToString() switch
            {
                "OK" => DriveHealth.Healthy, "Pred Fail" => DriveHealth.Warning, "Error" => DriveHealth.Unhealthy, _ => DriveHealth.Unknown,
            })).ToList();
        }
        catch (Exception e) when (e is ManagementException or UnauthorizedAccessException or COMException) { return []; }
    }

    private static (List<StartupEntry> Items, ProbeState State) CollectStartup()
    {
        try { return (StartupPrograms.Read().Select(i => new StartupEntry(i.Name, i.Place.ToString(), i.Command, i.Enabled)).ToList(), ProbeState.Available); }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException) { return ([], ProbeState.PermissionDenied); }
        catch (IOException) { return ([], ProbeState.Error); }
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

    /// <summary>Critical and error entries of the last 72 hours by source and number, newest message of each.</summary>
    private static (IReadOnlyList<EventGroup> Groups, ProbeState State) CollectErrors() => ReadLog<IReadOnlyList<EventGroup>>(
        "*[System[(Level=1 or Level=2) and TimeCreated[timediff(@SystemTime) <= 259200000]]]", [], records =>
        {
            var groups = new Dictionary<(string, int), (int Count, DateTimeOffset Last, string Message)>();
            foreach (var e in records)
            {
                var key = (e.ProviderName ?? "?", e.Id);
                groups[key] = groups.TryGetValue(key, out var g) ? g with { Count = g.Count + 1 } : (1, e.TimeCreated ?? DateTimeOffset.MinValue, Message(e));
            }
            return EventGroupsOf(groups);
        });

    private static IReadOnlyList<EventGroup> EventGroupsOf(Dictionary<(string Provider, int Id), (int Count, DateTimeOffset Last, string Message)> groups) =>
        KnownEvents.Order(groups.Select(g => KnownEvents.Describe(g.Key.Provider, g.Key.Id, g.Value.Count, g.Value.Last, g.Value.Message)));

    private static (IReadOnlyList<UpdateFailure> Failures, ProbeState State) CollectUpdateFailures() => ReadLog<IReadOnlyList<UpdateFailure>>(
        "*[System[Provider[@Name='Microsoft-Windows-WindowsUpdateClient'] and (EventID=19 or EventID=20) and TimeCreated[timediff(@SystemTime) <= 1209600000]]]", [], records =>
            UpdateHistory.Unresolved(records.Select(e =>
            {
                // 19: title, id, ... and 20: error code, title, id, ...
                var ok = e.Id == 19;
                var at = ok ? 0 : 1;
                string Text(int i) => i < e.Properties.Count ? e.Properties[i].Value?.ToString() ?? "" : "";
                var code = ok ? null : e.Properties.Count > 0 && e.Properties[0].Value is IConvertible v ? $"0x{unchecked((uint)Convert.ToInt64(v)):X8}" : null;
                return new UpdateEvent(e.TimeCreated ?? DateTimeOffset.MinValue, ok, Text(at), Text(at + 1), code);
            })));

    private static (T Value, ProbeState State) ReadLog<T>(string query, T empty, Func<IEnumerable<EventRecord>, T> read)
    {
        try
        {
            using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, query) { ReverseDirection = true });
            return (read(Records(reader)), ProbeState.Available);
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException) { return (empty, ProbeState.PermissionDenied); }
        catch (Exception e) when (e is EventLogException or IOException) { return (empty, ProbeState.Error); }

        static IEnumerable<EventRecord> Records(EventLogReader reader)
        {
            while (reader.ReadEvent() is { } entry) using (entry) yield return entry;
        }
    }

    private static string Message(EventRecord e)
    {
        try { return e.FormatDescription()?.Trim() ?? ""; }
        catch (EventLogException) { return ""; }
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
                using (var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "ipconfig.exe"), "/flushdns") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!)
                {
                    string outTxt = p.StandardOutput.ReadToEnd().Trim();
                    p.WaitForExit(8000);
                    return (p.ExitCode == 0, outTxt);
                }
            default:
                return (false, $"Unknown fix id: {fixId}");
        }
    }
}
