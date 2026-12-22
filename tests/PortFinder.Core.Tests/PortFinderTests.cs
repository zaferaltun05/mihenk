using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using PortFinder.Core;
using Xunit;

namespace PortFinder.Core.Tests;

public sealed class PortFinderTests
{
    [Fact]
    public void Read_FindsRealPortsOfThisProcess()
    {
        using var tcp = new TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        using var tcp6 = new TcpListener(IPAddress.IPv6Any, 0);
        tcp6.Start();
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, 0));

        var mine = PortTable.Read().Where(l => l.ProcessId == Environment.ProcessId).ToList();

        Assert.Contains(new(Protocol.Tcp, IPAddress.Loopback, ((IPEndPoint)tcp.LocalEndpoint).Port, Environment.ProcessId), mine);
        Assert.Contains(new(Protocol.Tcp, IPAddress.IPv6Any, ((IPEndPoint)tcp6.LocalEndpoint).Port, Environment.ProcessId), mine);
        Assert.Contains(new(Protocol.Udp, IPAddress.Any, ((IPEndPoint)udp.Client.LocalEndPoint!).Port, Environment.ProcessId), mine);
        Assert.Contains(mine, l => l.ThisComputerOnly);
    }

    [Fact]
    public void Parse_StopsAtTheEndOfAShortTable()
    {
        Assert.Empty(PortTable.Parse([], Protocol.Tcp, false));
        Assert.Empty(PortTable.Parse([9, 0, 0, 0, 1, 2, 3], Protocol.Udp, true));
    }

    [Fact]
    public void ParseReserved_ReadsNumbersInAnyLanguage()
    {
        const string text = "\r\nProtokol tcp Bağlantı Noktası Dışlama Aralıkları\r\n\r\nBaşlangıç    Bitiş\r\n----------    --------\r\n      5357        5357\r\n     50000       50059     *\r\n\r\n* - Yönetilen dışlamalar.\r\n";
        Assert.Equal([(5357, 5357), (50000, 50059)], PortTable.ParseReserved(text));
    }

    [Fact]
    public void Check_ProtectsWindowsAndServices()
    {
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var now = DateTime.Now;
        Assert.Equal(CloseBlock.System, Owners.Check(new(4, "System", null, null, [])));
        Assert.Equal(CloseBlock.Service, Owners.Check(new(900, "db", @"C:\db\db.exe", now, ["Database"])));
        Assert.Equal(CloseBlock.WindowsProgram, Owners.Check(new(900, "x", windows + @"\System32\x.exe", now, [])));
        Assert.Equal(CloseBlock.Unknown, Owners.Check(new(900, "x", null, null, [])));
        Assert.Equal(CloseBlock.None, Owners.Check(new(900, "node", @"C:\node\node.exe", now, [])));
    }

    [Fact]
    public void Close_EndsTheShownProcessOnly()
    {
        // A copy outside the Windows folder, started and ended by this test.
        string folder = Directory.CreateTempSubdirectory("portfinder").FullName, copy = Path.Combine(folder, "waits.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), copy);
        using var process = Process.Start(new ProcessStartInfo(copy, "-n 60 127.0.0.1") { CreateNoWindow = true })!;
        try
        {
            var owner = Owners.Read([process.Id])[process.Id];
            Assert.Equal(copy, owner.Path, ignoreCase: true);
            Assert.Equal(CloseOutcome.AlreadyGone, Owners.Close(owner with { Started = owner.Started!.Value.AddSeconds(-5) }));
            Assert.False(process.HasExited);
            Assert.Contains($"-Id {owner.ProcessId}\nif ($p.StartTime.Ticks -eq {owner.Started!.Value.Ticks})", Owners.CloseScript(owner));
            Assert.Throws<ArgumentException>(() => Owners.CloseScript(owner with { Services = ["x"] }));
            Assert.Equal(CloseOutcome.Closed, Owners.Close(owner));
            Assert.Equal(CloseOutcome.AlreadyGone, Owners.Close(owner));
        }
        finally
        {
            if (!process.HasExited) process.Kill();
            process.WaitForExit();
            try { Directory.Delete(folder, true); } catch (UnauthorizedAccessException) { }
        }
    }

    [Fact]
    public void Read_FindsServices()
    {
        var owners = Owners.Read(Process.GetProcessesByName("svchost").Select(p => p.Id));
        Assert.Contains(owners.Values, o => o.Services.Count > 0);
    }
}
