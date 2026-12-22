using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace PortFinder.Core;

/// <param name="Started">Identifies the process together with its number, because Windows uses numbers again.</param>
/// <param name="Services">Names of the Windows services running in this process.</param>
public sealed record Owner(int ProcessId, string Name, string? Path, DateTime? Started, IReadOnlyList<string> Services);

public enum CloseBlock { None, System, Service, WindowsProgram, Unknown }

public enum CloseOutcome { Closed, AlreadyGone, Denied, StillRunning }

public static class Owners
{
    private static readonly string WindowsFolder = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    public static IReadOnlyDictionary<int, Owner> Read(IEnumerable<int> processIds)
    {
        var services = Services();
        return processIds.Distinct().ToDictionary(id => id, id => Describe(id, services.GetValueOrDefault(id) ?? []));
    }

    /// <summary>Why this program must not be closed from here, or None.</summary>
    public static CloseBlock Check(Owner o)
    {
        if (o.ProcessId <= 4) return CloseBlock.System;
        if (o.ProcessId == Environment.ProcessId) return CloseBlock.System;
        if (o.Services.Count > 0) return CloseBlock.Service;
        if (o.Path is null || o.Started is null) return CloseBlock.Unknown;
        return o.Path.StartsWith(WindowsFolder + "\\", StringComparison.OrdinalIgnoreCase) ? CloseBlock.WindowsProgram : CloseBlock.None;
    }

    /// <summary>Ends exactly the process that was shown. A new process that got the same number is left alone.</summary>
    public static CloseOutcome Close(Owner o)
    {
        if (Check(o) != CloseBlock.None) return CloseOutcome.Denied;
        try
        {
            using var process = Process.GetProcessById(o.ProcessId);
            if (process.StartTime != o.Started) return CloseOutcome.AlreadyGone;
            process.Kill();
            return process.WaitForExit(5000) ? CloseOutcome.Closed : CloseOutcome.StillRunning;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return CloseOutcome.AlreadyGone; }
        catch (Win32Exception) { return CloseOutcome.Denied; }
    }

    /// <summary>For the elevated side, when the program itself runs as administrator. Made of two numbers only.</summary>
    public static string CloseScript(Owner o) => Check(o) != CloseBlock.None ? throw new ArgumentException("This program cannot be closed here.")
        : FormattableString.Invariant($"$p = Get-Process -Id {o.ProcessId}\nif ($p.StartTime.Ticks -eq {o.Started!.Value.Ticks}) {{ $p.Kill(); if ($p.WaitForExit(5000)) {{ $r = 'exit 0' }} }}\n");

    private static Owner Describe(int id, IReadOnlyList<string> services)
    {
        if (id == 0) return new(id, "Idle", null, null, services);
        if (id == 4) return new(id, "System", null, null, services);
        try
        {
            using var process = Process.GetProcessById(id);
            DateTime? started = null;
            try { started = process.StartTime; } catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
            return new(id, process.ProcessName, ImagePath(id), started, services);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return new(id, "?", null, null, services); }
    }

    private static string? ImagePath(int id)
    {
        nint handle = OpenProcess(0x1000, false, id); // PROCESS_QUERY_LIMITED_INFORMATION
        if (handle == 0) return null;
        try
        {
            var name = new StringBuilder(1024);
            int size = name.Capacity;
            return QueryFullProcessImageName(handle, 0, name, ref size) ? name.ToString() : null;
        }
        finally { CloseHandle(handle); }
    }

    /// <summary>Services by process number. Empty when Windows does not answer; closing then still stops at the Windows folder check.</summary>
    private static Dictionary<int, List<string>> Services()
    {
        var result = new Dictionary<int, List<string>>();
        nint manager = OpenSCManager(null, null, 0x0004); // SC_MANAGER_ENUMERATE_SERVICE
        if (manager == 0) return result;
        nint buffer = 0;
        try
        {
            int resume = 0;
            EnumServicesStatusEx(manager, 0, 0x30, 1, 0, 0, out int needed, out _, ref resume, null);
            int size = needed + 16384;
            buffer = Marshal.AllocHGlobal(size);
            resume = 0;
            if (!EnumServicesStatusEx(manager, 0, 0x30, 1, buffer, size, out _, out int count, ref resume, null)) return result;
            int row = Marshal.SizeOf<ServiceRow>();
            for (int i = 0; i < count; i++)
            {
                var service = Marshal.PtrToStructure<ServiceRow>(buffer + i * row);
                if (!result.TryGetValue(service.ProcessId, out var names)) result[service.ProcessId] = names = [];
                names.Add(Marshal.PtrToStringUni(service.DisplayName) ?? "");
            }
            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
            CloseServiceHandle(manager);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceRow
    {
        public nint Name, DisplayName;
        public int Type, State, Accepts, ExitCode, SpecificExitCode, CheckPoint, WaitHint, ProcessId, Flags;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint OpenProcess(int access, bool inherit, int id);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(nint process, int flags, StringBuilder name, ref int size);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint OpenSCManager(string? machine, string? database, int access);

    [DllImport("advapi32.dll")]
    private static extern bool CloseServiceHandle(nint handle);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool EnumServicesStatusEx(nint manager, int level, int type, int state, nint buffer, int size, out int needed, out int count, ref int resume, string? group);
}
