using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Win32;
using WinDoctor.Core.Analysis;
using WinDoctor.Core.Repair;
using WinDoctor.Core.Windows;
using Xunit;

[assembly: SupportedOSPlatform("windows")]

namespace WinDoctor.Core.Tests;

/// <summary>Works on made-up keys under HKCU\Software\MihenkTest-*, a temporary folder and stand-in tools only.</summary>
public sealed class SystemToolsTests : IDisposable
{
    private readonly string _path = $@"Software\MihenkTest-{Guid.NewGuid():N}";
    private readonly RegistryKey _user, _machine;
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("mihenk-test-");
    private readonly DateTime _now = new(2026, 12, 22, 10, 0, 0, DateTimeKind.Utc);
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Run32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";

    public SystemToolsTests()
    {
        _user = Registry.CurrentUser.CreateSubKey(_path + @"\user");
        _machine = Registry.CurrentUser.CreateSubKey(_path + @"\machine");
    }

    public void Dispose()
    {
        _user.Dispose(); _machine.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_path);
        _folder.Delete(true);
    }

    private static void Put(RegistryKey root, string path, string name, object value) { using var k = root.CreateSubKey(path); k.SetValue(name, value); }

    private StartupStore Store() => new(_user, _machine, _folder.FullName, Path.Combine(_folder.FullName, "none"), _ => new ProgramInfo("Described", "Maker"));

    [Fact]
    public void Startup_ReadsEveryPlaceWithItsOwnState()
    {
        Put(_user, Run, "a", @"C:\x\a.exe -q"); Put(_user, Approved + @"\Run", "a", new byte[] { 3, 0, 0, 0 });
        Put(_user, Run, "updater", @"C:\x\Update.exe --start"); Put(_user, Approved + @"\Run", "updater", new byte[] { 2, 0, 0, 0 });
        Put(_machine, Run, "m", @"C:\x\m.exe");
        Put(_machine, Run32, "m", @"C:\x\m32.exe"); Put(_machine, Approved + @"\Run32", "m", new byte[] { 7, 0, 0, 0 });
        Put(_user, Approved + @"\Run", "gone", new byte[] { 3, 0, 0, 0 }); // state without an entry is not an item
        File.WriteAllText(Path.Combine(_folder.FullName, "Tool.lnk"), ""); File.WriteAllText(Path.Combine(_folder.FullName, "desktop.ini"), "");
        Put(_user, Approved + @"\StartupFolder", "Tool.lnk", new byte[] { 3, 0, 0, 0 });

        var items = Store().Read().ToDictionary(i => i.Id);

        Assert.Equal(["MachineRun32|m", "MachineRun|m", "UserFolder|Tool.lnk", "UserRun|a", "UserRun|updater"], items.Keys.Order(StringComparer.Ordinal));
        Assert.Equal((false, true, true, false, false), (items["UserRun|a"].Enabled, items["UserRun|updater"].Enabled, items["MachineRun|m"].Enabled, items["MachineRun32|m"].Enabled, items["UserFolder|Tool.lnk"].Enabled));
        Assert.Equal(("Described", "updater", "Tool"), (items["UserRun|a"].Name, items["UserRun|updater"].Name, items["UserFolder|Tool.lnk"].Name));
    }

    [Fact]
    public void Startup_SwitchingKeepsTheEntryAndStoresTheStateLikeTaskManager()
    {
        Put(_user, Run, "a", @"C:\x\a.exe");
        var store = Store();
        store.SetForUser(store.Read().Single(), false, _now);
        Assert.False(store.Read().Single().Enabled);
        using (var k = _user.OpenSubKey(Approved + @"\Run")!)
        {
            var data = (byte[])k.GetValue("a")!;
            Assert.Equal(12, data.Length);
            Assert.Equal(3, data[0]);
            Assert.Equal(_now, DateTime.FromFileTimeUtc(BitConverter.ToInt64(data, 4)));
        }
        store.SetForUser(store.Read().Single(), true, _now);
        Assert.True(store.Read().Single().Enabled);
        Assert.Equal(6, StartupStore.Approval([7, 0], true, _now)[0]);
        using var run = _user.OpenSubKey(Run)!;
        Assert.Equal(@"C:\x\a.exe", run.GetValue("a"));
    }

    [Fact]
    public void Startup_MachineItemBecomesOneRegCallAndOddNamesAreRefused()
    {
        Put(_machine, Run32, "My App", @"C:\x\m.exe");
        var store = Store();
        var item = store.Read().Single();
        Assert.Throws<InvalidOperationException>(() => store.SetForUser(item, false, _now));
        Assert.StartsWith($"add \"HKLM\\{Approved}\\Run32\" /v \"My App\" /t REG_BINARY /d 03", store.ElevatedArguments(item, false, _now));
        foreach (var bad in new[] { "a\" /d 00 \"", "a\\", "a\nb", "" })
            Assert.Throws<InvalidOperationException>(() => store.ElevatedArguments(item with { ValueName = bad }, false, _now));
    }

    [Fact]
    public void Programs_HidesComponentsSortsBySizeAndBuildsTheCommand()
    {
        const string u = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\", u32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\";
        const string id = "{11111111-2222-3333-4444-555555555555}";
        Put(_machine, u + id, "DisplayName", "Msi"); Put(_machine, u + id, "WindowsInstaller", 1); Put(_machine, u + id, "UninstallString", $"MsiExec.exe /I{id}"); Put(_machine, u + id, "EstimatedSize", 2048);
        Put(_user, u + "Big", "DisplayName", "Big"); Put(_user, u + "Big", "EstimatedSize", 4096); Put(_user, u + "Big", "UninstallString", "\"C:\\x y\\u.exe\" /s");
        Put(_machine, u32 + "NoSize", "DisplayName", "NoSize"); Put(_machine, u32 + "NoSize", "NoRemove", 1); Put(_machine, u32 + "NoSize", "UninstallString", "u.exe");
        Put(_machine, u + "Part", "DisplayName", "Part"); Put(_machine, u + "Part", "SystemComponent", 1);
        Put(_machine, u + "Kb", "DisplayName", "Kb"); Put(_machine, u + "Kb", "ParentKeyName", "Big");
        Put(_machine, u + "Nameless", "EstimatedSize", 1);

        var list = InstalledPrograms.Read(_user, _machine, @"C:\Windows\system32");

        Assert.Equal(["Big", "Msi", "NoSize"], list.Select(p => p.Name));
        Assert.Equal((4096 * 1024L, null), (list[0].SizeBytes, list[2].SizeBytes));
        Assert.Equal($"\"C:\\Windows\\system32\\msiexec.exe\" /X{id}", list[1].Command);
        Assert.Null(list[2].Command);
    }

    [Theory]
    [InlineData("\"C:\\a b\\u.exe\" /s", @"C:\a b\u.exe", "/s")]
    [InlineData(@"C:\a b\u.exe /s", @"C:\a b\u.exe", "/s")]
    [InlineData(@"C:\gone dir\x.exe /q", @"C:\gone dir\x.exe", "/q")]
    [InlineData("winget uninstall x", "winget", "uninstall x")]
    public void CommandLine_SplitsProgramAndArguments(string command, string file, string arguments) =>
        Assert.Equal((file, arguments), CommandLine.Split(command, f => f == @"C:\a b\u.exe"));

    [Fact]
    public void Updates_OnlyFailuresWithoutALaterInstallRemain()
    {
        UpdateEvent E(int hour, bool ok, string title, string id) => new(new DateTimeOffset(_now).AddHours(hour), ok, title, id, ok ? null : "0x80073D02");
        var left = UpdateHistory.Unresolved([
            E(0, false, "Defender KB2267602 (1.1)", "a"), E(1, true, "Defender KB2267602 (1.2)", "b"),
            E(0, true, "Cumulative KB5000001", "c"), E(1, false, "Cumulative KB5000001", "c"), E(2, false, "Cumulative KB5000001", "c"),
            E(0, false, "9PLM9XGG6VKS-Some.App", "d")]);
        Assert.Equal(["Cumulative KB5000001", "Some.App"], left.Select(f => f.Title));
        Assert.Equal((false, true, true), (left[0].FromStore, left[1].FromStore, left[1].InUse));
    }

    [Theory]
    [InlineData("Microsoft-Windows-DistributedCOM", 10016, 300, false, true)] // noise never warns
    [InlineData("Microsoft-Windows-Kernel-Power", 41, 1, true, true)]
    [InlineData("Someone", 1, 4, false, false)]
    [InlineData("Someone", 1, 5, true, false)] // unknown, but keeps repeating
    public void Events_AttentionDependsOnKindAndRepetition(string provider, int id, int count, bool attention, bool known)
    {
        var g = KnownEvents.Describe(provider, id, count, _now, "text");
        Assert.Equal((attention, known), (g.NeedsAttention, g.Tr is not null));
    }

    [Theory]
    [InlineData("\r\n\r\n[==   12.3%   ]\r[=====100.0%=====]\r\nDone.\r\n\r\n@@exit 0\r\n", RepairOutcome.Completed, 100.0, "Done.")]
    [InlineData("Doğrulama %45 tamamlandı\r@@exit 3010\n", RepairOutcome.RestartNeeded, 45.0, "")]
    [InlineData("recent point\n@@skipped 0\n", RepairOutcome.Skipped, null, "recent point")]
    [InlineData("access denied\n@@failed 1\n", RepairOutcome.Failed, null, "access denied")]
    [InlineData("Verification 7% complete.\rhalf", RepairOutcome.Lost, 7.0, "half")]
    public void RepairOutput_ReadsProgressResultAndText(string text, RepairOutcome outcome, double? percent, string rest)
    {
        var output = new RepairOutput();
        foreach (var part in text.Chunk(7)) output.Add(part); // arrives in pieces
        var r = output.Result("x");
        Assert.Equal((outcome, percent, rest), (r.Outcome, output.Percent, r.Text));
    }

    [Fact]
    public void RepairOperations_AreAFixedList()
    {
        Assert.Equal(["flush-dns", "restore-point", "sfc-scan", "dism-health"], RepairOperation.All.Select(o => o.Id));
        Assert.Throws<ArgumentException>(() => RepairOperation.Find("sfc-scan; calc"));
        Assert.All(RepairOperation.All, o => Assert.DoesNotContain('"', o.Script("p"))); // passed as one quoted argument
        Assert.StartsWith(Environment.SystemDirectory, RepairRunner.Elevated("x").FileName);
    }

    /// <summary>The real script, pipe and reader, without elevation and with ping.exe in place of the repair tool.</summary>
    [Fact]
    public async Task RepairRunner_ReportsThroughThePipe()
    {
        var real = RepairOperation.Find("dism-health").Script("PIPE");
        string Script(string pipe) => real.Replace("PIPE", pipe).Replace("'Dism.exe'", "'PING.EXE'").Replace("/Online /Cleanup-Image /RestoreHealth", "-n 1 127.0.0.1");
        Assert.DoesNotContain("Dism", Script("x"), StringComparison.OrdinalIgnoreCase);
        var r = await RepairRunner.RunAsync("t", Script, _ => { }, Unelevated);
        Assert.Equal((RepairOutcome.Completed, 0), (r.Outcome, r.ExitCode));
        Assert.Contains("127.0.0.1", r.Text);
    }

    [Fact]
    public async Task RepairRunner_RefusedPromptAndSilentProcess()
    {
        var refused = await RepairRunner.RunAsync("t", p => p, _ => { }, _ => throw new Win32Exception(1223));
        Assert.Equal(RepairOutcome.Refused, refused.Outcome);
        var silent = await RepairRunner.RunAsync("t", _ => "exit 5", _ => { }, Unelevated, TimeSpan.FromSeconds(2));
        Assert.Equal(RepairOutcome.Failed, silent.Outcome);
    }

    private static Process? Unelevated(ProcessStartInfo info)
    {
        info.Verb = ""; info.UseShellExecute = false; info.CreateNoWindow = true;
        return Process.Start(info);
    }
}
