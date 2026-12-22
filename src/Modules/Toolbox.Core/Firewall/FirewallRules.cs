using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Toolbox.Core.Firewall;

/// <param name="Program">Full path; null when the rule is not about one program.</param>
/// <param name="Dead">The program of the rule no longer exists.</param>
/// <param name="Locked">Windows itself needs the rule for a working network.</param>
/// <param name="Own">Made by Mihenk.</param>
public sealed record FirewallRule(string Id, string Name, bool Inbound, bool Allow, bool Enabled, string? Program, string? Service, string? Package, string Protocol, string? Ports, string? Remote, string Profiles, bool Dead, bool Locked, bool Own);

/// <summary>Reads the rules of the built-in firewall from where Windows keeps them. Reading needs no permission.</summary>
public static class FirewallRules
{
    private const string Key = @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules";
    public const string OwnGroup = "Mihenk";

    /// <summary>The kinds of network in use right now for which Windows Firewall is off, so that no rule has any effect there.</summary>
    public static IReadOnlyList<string> SwitchedOff()
    {
        dynamic policy = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2", true)!)!;
        try { return SwitchedOff((int)policy.CurrentProfileTypes, kind => (bool)policy.FirewallEnabled[kind]); }
        finally { Marshal.FinalReleaseComObject(policy); }
    }

    internal static IReadOnlyList<string> SwitchedOff(int inUse, Func<int, bool> enabled) =>
        [.. new[] { (1, "Domain"), (2, "Private"), (4, "Public") }.Where(k => (inUse & k.Item1) != 0 && !enabled(k.Item1)).Select(k => k.Item2)];

    public static IReadOnlyList<FirewallRule> Read()
    {
        using var key = Registry.LocalMachine.OpenSubKey(Key) ?? throw new IOException("The firewall rules cannot be read.");
        var names = new Dictionary<string, string>();
        string Text(string s) => !s.StartsWith('@') ? s : names.TryGetValue(s, out var known) ? known : names[s] = Resource(s);
        return [.. key.GetValueNames().Select(id => key.GetValue(id) is string v ? Parse(id, v, Missing, Text) : null).OfType<FirewallRule>()
            .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>True only when Windows says the file is not there. A file that may not be looked at counts as present.</summary>
    internal static bool Missing(string path)
    {
        try { File.GetAttributes(path); return false; }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    /// <summary>"v2.33|Action=Allow|Active=TRUE|Dir=In|Protocol=6|LPort=80|App=C:\...|Name=...|". Null when it is not a rule.</summary>
    internal static FirewallRule? Parse(string id, string value, Func<string, bool> missing, Func<string, string> text)
    {
        if (!value.StartsWith('v')) return null;
        var all = value.Split('|').Select(p => p.Split('=', 2)).Where(p => p.Length == 2).ToLookup(p => p[0], p => p[1], StringComparer.OrdinalIgnoreCase);
        string? One(string k) => all[k].FirstOrDefault() is { Length: > 0 } v ? v : null;
        string? Many(params string[] k) => string.Join(", ", k.SelectMany(x => all[x])) is { Length: > 0 } v ? v : null;
        var app = One("App");
        var path = app is null || app.Equals("System", StringComparison.OrdinalIgnoreCase) ? null : Environment.ExpandEnvironmentVariables(app);
        // Only a plain local path can be called missing; a network share may just be offline.
        var dead = path is { Length: > 3 } && path[1] == ':' && Directory.Exists(path[..3]) && missing(path);
        var protocol = One("Protocol") switch { null => "*", "6" => "TCP", "17" => "UDP", "1" => "ICMP", "58" => "ICMPv6", var p => p };
        var group = One("EmbedCtxt");
        return new(id, text(One("Name") ?? id), One("Dir") != "Out", One("Action") == "Allow", One("Active") == "TRUE", path, One("Svc") is { } s && s != "*" ? s : null, One("AppPkgId"),
            protocol, Many("LPort", "LPort2_10") ?? Many("RPort", "RPort2_10"), Many("RA4", "RA6", "RA42", "RA62"), Many("Profile") ?? "*", dead,
            id.StartsWith("CoreNet-", StringComparison.OrdinalIgnoreCase) || group?.Contains("FirewallAPI.dll,-25000", StringComparison.OrdinalIgnoreCase) == true, group == OwnGroup);
    }

    /// <summary>Names the elevated command takes literally: no wildcard, quote or space tricks.</summary>
    internal static bool SafeId(string id) => id.Length is > 0 and < 200 && Regex.IsMatch(id, @"^[\w{}().\-]+( [\w{}().\-]+)*$", RegexOptions.CultureInvariant) && id.All(char.IsAscii);

    private static string Resource(string source)
    {
        var buffer = new StringBuilder(1024);
        return SHLoadIndirectString(source, buffer, buffer.Capacity, IntPtr.Zero) == 0 && buffer.Length > 0 ? buffer.ToString() : PackageName(source);
    }

    /// <summary>Rules of apps that are gone point to a text that is gone too; the name of the app is still in the address.</summary>
    internal static string PackageName(string source) => source.StartsWith("@{", StringComparison.Ordinal) && source.IndexOf('_') is > 2 and var end ? source[2..end] : source;

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHLoadIndirectString(string source, StringBuilder target, int size, IntPtr reserved);
}

/// <summary>Scripts for the elevated side. Rules are switched, never rewritten; only Mihenk's own rules can be deleted.</summary>
public static class FirewallScript
{
    public static string Switch(IReadOnlyCollection<FirewallRule> rules, bool on)
    {
        if (rules.Count is 0 or > 300 || rules.Any(r => !FirewallRules.SafeId(r.Id) || (r.Locked && !on))) throw new ArgumentException("These rules cannot be changed here.");
        return $"Set-NetFirewallRule -Name {string.Join(',', rules.Select(r => $"'{r.Id}'"))} -Enabled {(on ? "True" : "False")}\n$r = 'exit 0'\n";
    }

    /// <summary>The path can hold any letter, so it travels as Base64 and is never read as script text.</summary>
    public static string Block(string program)
    {
        if (!Path.IsPathFullyQualified(program) || !program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(program)) throw new FileNotFoundException(program);
        if (Path.GetFullPath(program).StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Programs of Windows cannot be blocked here.");
        var path = Convert.ToBase64String(Encoding.UTF8.GetBytes(Path.GetFullPath(program)));
        return $"$p = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{path}'))\n"
            + $"[void](New-NetFirewallRule -Name 'Mihenk-{Guid.NewGuid():N}' -DisplayName ('Mihenk: ' + [IO.Path]::GetFileName($p)) -Group '{FirewallRules.OwnGroup}' -Program $p -Direction Outbound -Action Block)\n$r = 'exit 0'\n";
    }

    public static string Remove(FirewallRule rule) => rule.Own && FirewallRules.SafeId(rule.Id) ? $"Remove-NetFirewallRule -Name '{rule.Id}'\n$r = 'exit 0'\n" : throw new ArgumentException("Only rules made by Mihenk can be deleted.");
}
