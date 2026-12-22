using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace WinDoctor.Core.Repair;

/// <summary>
/// Runs one fixed repair with administrator rights and shows its output here. What gets elevated is Windows PowerShell
/// from the Windows folder with a constant script, not a file of ours: nothing on the elevated side lies in a folder
/// another program could write to. See docs/ELEVATION.md.
/// </summary>
[SupportedOSPlatform("windows")]
public static class RepairRunner
{
    private const int Cancelled = 1223; // ERROR_CANCELLED: the permission prompt was refused

    public static ProcessStartInfo Elevated(string script)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Environment.SystemDirectory,
        };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-Command", script }) info.ArgumentList.Add(a);
        return info;
    }

    public static Task<RepairResult> RunAsync(RepairOperation op, Action<double?> progress) => RunAsync(op.Id, op.Script, progress, Process.Start);

    /// <summary>Runs a script another module built. It sets $r to the outcome and may write lines to $w.</summary>
    public static Task<RepairResult> RunScriptAsync(string id, string body) => RunAsync(id, pipe => RepairOperation.Wrap(pipe, body), _ => { }, Process.Start);

    /// <param name="start">Starts the process; tests pass one that needs no permission.</param>
    internal static async Task<RepairResult> RunAsync(string id, Func<string, string> script, Action<double?> progress, Func<ProcessStartInfo, Process?> start, TimeSpan? connectWithin = null)
    {
        var name = "mihenk-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        await using var pipe = CreatePipe(name);
        Process process;
        try
        {
            process = await Task.Run(() => start(Elevated(script(name)))).ConfigureAwait(false) ?? throw new InvalidOperationException("The repair did not start.");
        }
        catch (Win32Exception e) when (e.NativeErrorCode == Cancelled) { return new(id, RepairOutcome.Refused, null, ""); }
        catch (Win32Exception e) { return new(id, RepairOutcome.Failed, null, e.Message); }

        using (process)
        {
            var output = new RepairOutput();
            using var wait = new CancellationTokenSource(connectWithin ?? TimeSpan.FromSeconds(60));
            try { await pipe.WaitForConnectionAsync(wait.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return new(id, RepairOutcome.Failed, null, ""); }

            // Only the process that was just started may report.
            if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out var client) || client != process.Id)
                return new(id, RepairOutcome.Lost, null, "");

            using var reader = new StreamReader(pipe, Encoding.UTF8);
            var buffer = new char[256];
            try
            {
                for (int n; (n = await reader.ReadAsync(buffer).ConfigureAwait(false)) > 0;)
                    if (output.Add(buffer.AsSpan(0, n))) progress(output.Percent);
            }
            catch (IOException) { } // the elevated side ended early: no closing marker, reported as lost
            return output.Result(id);
        }
    }

    /// <summary>A one-way pipe with a random name, one instance, open to this user and administrators only.</summary>
    private static NamedPipeServerStream CreatePipe(string name)
    {
        var access = new PipeSecurity();
        access.AddAccessRule(new(WindowsIdentity.GetCurrent().User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        access.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.Write | PipeAccessRights.Synchronize, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 0, 0, access);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(IntPtr pipe, out int clientProcessId);
}
