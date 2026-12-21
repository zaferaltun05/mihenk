using System.Buffers.Binary;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace WinDoctor.Core.Windows;

public enum StartupPlace { UserRun, MachineRun, MachineRun32, UserFolder, CommonFolder }

/// <param name="Id">Place and value or file name; the page refers to an item only by this.</param>
public sealed record StartupItem(string Id, string Name, string? Publisher, string Command, StartupPlace Place, string ValueName, bool Enabled)
{
    public bool MachineWide => Place is StartupPlace.MachineRun or StartupPlace.MachineRun32 or StartupPlace.CommonFolder;
}

/// <summary>What the file behind a startup command says about itself.</summary>
public sealed record ProgramInfo(string? Description, string? Company);

/// <summary>
/// Programs that open at sign-in: the Run keys and Startup folders, with the on/off state Task Manager keeps under
/// StartupApproved. Switching writes only that state; the entry itself is never changed or removed.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class StartupStore(RegistryKey user, RegistryKey machine, string userFolder, string commonFolder,
    Func<string, ProgramInfo?>? describe = null, Func<string, string?>? shortcutTarget = null)
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Run32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";

    /// <summary>Programs that only run another one; their own description would be misleading.</summary>
    private static readonly HashSet<string> Hosts = new(StringComparer.OrdinalIgnoreCase)
        { "update.exe", "rundll32.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "wscript.exe", "cscript.exe", "explorer.exe", "msiexec.exe", "javaw.exe", "java.exe", "python.exe", "pythonw.exe", "node.exe" };

    public IReadOnlyList<StartupItem> Read()
    {
        var list = new List<StartupItem>();
        ReadRun(user, Run, StartupPlace.UserRun, list);
        ReadRun(machine, Run, StartupPlace.MachineRun, list);
        ReadRun(machine, Run32, StartupPlace.MachineRun32, list);
        ReadFolder(userFolder, StartupPlace.UserFolder, list);
        ReadFolder(commonFolder, StartupPlace.CommonFolder, list);
        return [.. list.OrderByDescending(i => i.Enabled).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Changes a per-user item. Machine-wide items need <see cref="ElevatedArguments"/>.</summary>
    public void SetForUser(StartupItem item, bool enabled, DateTime now)
    {
        if (item.MachineWide) throw new InvalidOperationException("Machine-wide items need administrator permission.");
        using var key = user.CreateSubKey(ApprovedPath(item.Place), writable: true);
        key.SetValue(item.ValueName, Approval(key.GetValue(item.ValueName) as byte[], enabled, now), RegistryValueKind.Binary);
    }

    /// <summary>
    /// Arguments of the one reg.exe call that switches a machine-wide item. The value name comes from the registry or the
    /// Startup folder, never from the page; a name that could break out of the quotes is refused.
    /// </summary>
    public string ElevatedArguments(StartupItem item, bool enabled, DateTime now)
    {
        if (!item.MachineWide) throw new InvalidOperationException("Not a machine-wide item.");
        if (item.ValueName.Length == 0 || item.ValueName.EndsWith('\\') || item.ValueName.Any(c => c == '"' || char.IsControl(c)))
            throw new InvalidOperationException("This entry has an unusual name. Change it in Task Manager.");
        using var key = machine.OpenSubKey(ApprovedPath(item.Place));
        var data = Convert.ToHexString(Approval(key?.GetValue(item.ValueName) as byte[], enabled, now));
        return $"add \"HKLM\\{ApprovedPath(item.Place)}\" /v \"{item.ValueName}\" /t REG_BINARY /d {data} /f /reg:64";
    }

    /// <summary>An even first byte means on, an odd one off; switched-off entries also carry the time.</summary>
    public static bool IsEnabled(byte[]? state) => state is not { Length: > 0 } || (state[0] & 1) == 0;

    public static byte[] Approval(byte[]? current, bool enabled, DateTime now)
    {
        var data = new byte[12];
        var kind = current is { Length: > 0 } && current[0] is 6 or 7 ? 6 : 2;
        data[0] = (byte)(enabled ? kind : kind + 1);
        if (!enabled) BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(4), now.ToFileTimeUtc());
        return data;
    }

    private static string ApprovedPath(StartupPlace place) => Approved + place switch
    {
        StartupPlace.MachineRun32 => @"\Run32",
        StartupPlace.UserFolder or StartupPlace.CommonFolder => @"\StartupFolder",
        _ => @"\Run",
    };

    private bool State(StartupPlace place, string name)
    {
        using var key = (place is StartupPlace.UserRun or StartupPlace.UserFolder ? user : machine).OpenSubKey(ApprovedPath(place));
        return IsEnabled(key?.GetValue(name) as byte[]);
    }

    private void ReadRun(RegistryKey root, string path, StartupPlace place, List<StartupItem> list)
    {
        using var key = root.OpenSubKey(path);
        foreach (var name in key?.GetValueNames() ?? [])
            if (name.Length > 0 && key!.GetValue(name)?.ToString() is { Length: > 0 } command) list.Add(Item(place, name, name, command));
    }

    private void ReadFolder(string folder, StartupPlace place, List<StartupItem> list)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles())
        {
            if (file.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
            var target = file.Extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase) ? shortcutTarget?.Invoke(file.FullName) : null;
            list.Add(Item(place, file.Name, Path.GetFileNameWithoutExtension(file.Name), string.IsNullOrEmpty(target) ? file.FullName : $"\"{target}\""));
        }
    }

    private StartupItem Item(StartupPlace place, string valueName, string label, string command)
    {
        var exe = CommandLine.Split(command).File;
        var info = describe?.Invoke(exe);
        var name = place is StartupPlace.UserFolder or StartupPlace.CommonFolder || string.IsNullOrWhiteSpace(info?.Description) || Hosts.Contains(Path.GetFileName(exe)) ? label : info.Description.Trim();
        return new($"{place}|{valueName}", name, string.IsNullOrWhiteSpace(info?.Company) ? null : info.Company.Trim(), command, place, valueName, State(place, valueName));
    }
}
