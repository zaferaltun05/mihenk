namespace WinDoctor.Core.Repair;

/// <summary>
/// The only things that can run elevated for a repair. The page names one by id; program and arguments are constants
/// here. Tool is null for the restore point, which is a PowerShell command itself.
/// </summary>
public sealed record RepairOperation(string Id, string Command, string? Tool, string Arguments, bool Utf16Output)
{
    public static IReadOnlyList<RepairOperation> All { get; } =
    [
        new("flush-dns", "ipconfig.exe /flushdns", "ipconfig.exe", "/flushdns", false), // newer Windows versions refuse this without administrator rights
        new("restore-point", "Checkpoint-Computer -Description 'Mihenk' -RestorePointType MODIFY_SETTINGS", null, "", false),
        new("sfc-scan", "sfc.exe /scannow", "sfc.exe", "/scannow", true),
        new("dism-health", "Dism.exe /Online /Cleanup-Image /RestoreHealth", "Dism.exe", "/Online /Cleanup-Image /RestoreHealth", false),
    ];

    public static RepairOperation Find(string id) => All.FirstOrDefault(o => o.Id == id) ?? throw new ArgumentException($"Unknown repair: {id}");

    /// <summary>
    /// The script that runs elevated. It only writes to the pipe and never reads from it, opens it at Identification
    /// level so the other end cannot act with its rights, and loads modules and tools from the Windows folder only.
    /// </summary>
    internal string Script(string pipe) => Wrap(pipe, Tool is null ? RestorePoint(Command) : RunTool(Tool, Arguments, Utf16Output));

    internal static string Wrap(string pipe, string body) => Head.Replace("PIPE", pipe) + body + Tail;

    private const string Head = """
        $ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'
        $env:PSModulePath = $PSHOME + '\Modules'
        $c = New-Object IO.Pipes.NamedPipeClientStream('.', 'PIPE', [IO.Pipes.PipeDirection]::Out, [IO.Pipes.PipeOptions]::None, [Security.Principal.TokenImpersonationLevel]::Identification)
        $c.Connect(15000)
        $w = New-Object IO.StreamWriter($c, (New-Object Text.UTF8Encoding($false))); $w.AutoFlush = $true
        $r = 'failed 1'
        try {

        """;

    private const string Tail = """

        } catch { $w.WriteLine(); $w.WriteLine($_.Exception.Message) }
        $w.WriteLine(); $w.WriteLine('@@' + $r); $w.Dispose()
        """;

    /// <summary>Windows silently skips a restore point when one is recent, so the newest number is compared.</summary>
    internal static string RestorePoint(string command) => $$"""
        $a = (Get-ComputerRestorePoint | Select-Object -Last 1).SequenceNumber
        {{command}} -WarningVariable v -WarningAction SilentlyContinue
        $b = (Get-ComputerRestorePoint | Select-Object -Last 1).SequenceNumber
        foreach ($t in $v) { $w.WriteLine([string]$t) }
        if ($b -and $b -ne $a) { $r = 'exit 0' } elseif ($v) { $r = 'skipped 0' }
        """;

    internal static string RunTool(string tool, string arguments, bool utf16) => $$"""
        $p = New-Object Diagnostics.Process; $i = $p.StartInfo
        $i.FileName = [IO.Path]::Combine([Environment]::SystemDirectory, '{{tool}}'); $i.Arguments = '{{arguments}}'
        $i.UseShellExecute = $false; $i.CreateNoWindow = $true; $i.RedirectStandardOutput = $true
        {{(utf16 ? "$i.StandardOutputEncoding = [Text.Encoding]::Unicode" : "$i.StandardOutputEncoding = [Text.Encoding]::GetEncoding([Globalization.CultureInfo]::CurrentCulture.TextInfo.OEMCodePage)")}}
        [void]$p.Start(); $n = New-Object char[] 256
        while (($k = $p.StandardOutput.Read($n, 0, 256)) -gt 0) { $w.Write($n, 0, $k) }
        $p.WaitForExit(); $r = 'exit ' + $p.ExitCode
        """;
}
