using System.Diagnostics;
using Toolbox.Core.Firewall;

namespace Toolbox.Core.Tests;

public class FirewallTests
{
    private static string Run(string script)
    {
        using var p = Process.Start(new ProcessStartInfo("powershell.exe") { ArgumentList = { "-NoProfile", "-NonInteractive", "-Command", script }, RedirectStandardOutput = true, StandardOutputEncoding = System.Text.Encoding.UTF8, CreateNoWindow = true })!;
        var text = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return text.Trim();
    }

    private const string Raw = "v2.33|Action=Allow|Active=TRUE|Dir=In|Protocol=6|Profile=Private|Profile=Domain|LPort=80|LPort=443|App=C:\\Gone\\a.exe|Name=@x.dll,-1|EmbedCtxt=Mihenk|";

    [Fact]
    public void Reads_firewall_rules()
    {
        var r = FirewallRules.Parse("{A-1}", Raw, _ => true, s => s == "@x.dll,-1" ? "Shown" : s)!;
        Assert.Equal(("Shown", true, true, true, "TCP", "80, 443", "Private, Domain", true, true), (r.Name, r.Inbound, r.Allow, r.Enabled, r.Protocol, r.Ports, r.Profiles, r.Dead, r.Own));
        Assert.False(FirewallRules.Parse("x", Raw.Replace("C:\\Gone\\a.exe", "System"), _ => true, s => s)!.Dead);
        Assert.True(FirewallRules.Parse("CoreNet-DNS-Out-UDP", Raw, _ => false, s => s)!.Locked);
        Assert.Null(FirewallRules.Parse("x", "", _ => true, s => s));
        Assert.Equal("Some.App", FirewallRules.PackageName("@{Some.App_1.0_x64__a?ms-resource://Some.App/x}"));
        Assert.NotEmpty(FirewallRules.Read());
        Assert.Equal(["Public"], FirewallRules.SwitchedOff(6, kind => kind == 2));
        Assert.Empty(FirewallRules.SwitchedOff(2, kind => kind == 2));
        FirewallRules.SwitchedOff(); // the real state differs by computer, reading it must work
    }

    [Fact]
    public void A_program_that_may_not_be_looked_at_is_not_called_missing()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir["a.exe"], "");
        Assert.False(FirewallRules.Missing(dir["a.exe"]));
        Assert.True(FirewallRules.Missing(dir["b.exe"]));
        Assert.True(FirewallRules.Missing(dir[@"no\b.exe"]));
        var folder = new DirectoryInfo(dir.Path).CreateSubdirectory("closed");
        File.WriteAllText(Path.Combine(folder.FullName, "c.exe"), "");
        var me = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
        var deny = new System.Security.AccessControl.FileSystemAccessRule(me, System.Security.AccessControl.FileSystemRights.FullControl, System.Security.AccessControl.InheritanceFlags.ObjectInherit, System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Deny);
        var rights = folder.GetAccessControl();
        rights.AddAccessRule(deny); folder.SetAccessControl(rights);
        try { Assert.False(FirewallRules.Missing(Path.Combine(folder.FullName, "c.exe"))); }
        finally { rights.RemoveAccessRule(deny); folder.SetAccessControl(rights); }
    }

    [Fact]
    public void Firewall_scripts_take_no_foreign_text()
    {
        FirewallRule Rule(string id, bool locked = false, bool own = false) => new(id, "n", true, true, true, null, null, null, "TCP", null, null, "*", false, locked, own);
        Assert.StartsWith("Set-NetFirewallRule -Name '{A-1}','vm-x' -Enabled False", FirewallScript.Switch([Rule("{A-1}"), Rule("vm-x")], false));
        Assert.All(["*", "a'b", "a\u2019b", "a;b", "a$b", ""], id => Assert.Throws<ArgumentException>(() => FirewallScript.Switch([Rule(id)], false)));
        Assert.Throws<ArgumentException>(() => FirewallScript.Switch([Rule("CoreNet-X", locked: true)], false));
        Assert.Throws<ArgumentException>(() => FirewallScript.Remove(Rule("{A}")));
        using var dir = new TempDir();
        var odd = dir["it\u2019s 'x'; calc.exe"];
        File.WriteAllText(odd, "");
        var script = FirewallScript.Block(odd);
        Assert.DoesNotContain("calc", script);
        Assert.Equal(odd, Run("[Console]::OutputEncoding = [Text.Encoding]::UTF8\n" + script.Split('\n')[0] + "\n$p").TrimStart('\uFEFF'));
        Assert.Throws<ArgumentException>(() => FirewallScript.Block(Path.Combine(Environment.SystemDirectory, "svchost.exe")));
    }
}
