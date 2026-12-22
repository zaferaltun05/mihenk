using System.Net;
using System.Text;
using LanRadar.Core;
using Xunit;

namespace LanRadar.Core.Tests;

public sealed class LanRadarTests
{
    private static LocalNetwork Net(string ip, int prefix) => new("x", IPAddress.Parse(ip), prefix, IPAddress.Parse("192.168.1.1"));

    [Theory]
    [InlineData("192.168.1.77", 24, 254, "192.168.1.1", "192.168.1.254", "192.168.1.0/24")]
    [InlineData("192.168.1.77", 26, 62, "192.168.1.65", "192.168.1.126", "192.168.1.64/26")]
    [InlineData("10.4.7.9", 22, 1022, "10.4.4.1", "10.4.7.254", "10.4.4.0/22")]
    [InlineData("10.4.7.9", 8, 254, "10.4.7.1", "10.4.7.254", "10.4.7.0/24")]
    public void Hosts_CoverTheNetworkAndStayBounded(string ip, int prefix, int count, string first, string last, string range)
    {
        var hosts = Net(ip, prefix).Hosts().ToList();
        Assert.Equal((count, first, last), (hosts.Count, hosts[0].ToString(), hosts[^1].ToString()));
        Assert.Equal(range, Net(ip, prefix).Range);
    }

    [Fact]
    public void Vendor_ComesFromTheBuiltInList()
    {
        Assert.Contains("Raspberry", Vendors.Find("B8:27:EB:00:00:01"));
        Assert.Null(Vendors.Find("02:00:00:00:00:01"));
        Assert.True(new Device("DA:A1:19:00:00:01", IPAddress.Loopback, null, null, null, DeviceKind.Unknown, null, []).RandomMac);
    }

    [Fact]
    public void NetBiosName_SkipsGroupNames()
    {
        byte[] Row(string name, byte suffix, byte flags) => [.. Encoding.ASCII.GetBytes(name.PadRight(15)), suffix, flags, 0];
        byte[] answer = [.. new byte[56], 2, .. Row("WORKGROUP", 0, 0x84), .. Row("OFFICE-PC", 0, 0x04)];
        Assert.Equal("OFFICE-PC", NameParser.NetBiosName(answer));
        Assert.Null(NameParser.NetBiosName(answer.AsSpan(0, 60)));
    }

    [Fact]
    public void ReverseName_FollowsPointersButNeverLoops()
    {
        byte[] query = NameParser.ReverseQuery(IPAddress.Parse("192.168.1.20"));
        byte[] answer = [.. query, 0xC0, 12, 0, 12, 0, 1, 0, 0, 0, 9, 0, 15, 8, .. "Mia-iPad"u8, 5, .. "local"u8, 0];
        answer[7] = 1;
        Assert.Equal("Mia-iPad", NameParser.ReverseName(answer));
        byte[] loop = [0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0xC0, 12];
        Assert.Null(NameParser.ReverseName(loop));
        var random = new Random(1);
        for (int i = 0; i < 5000; i++)
        {
            var broken = (byte[])answer.Clone();
            for (int j = 0; j < 4; j++) broken[random.Next(broken.Length)] = (byte)random.Next(256);
            NameParser.ReverseName(broken.AsSpan(0, random.Next(broken.Length)));
            NameParser.NetBiosName(broken);
        }
    }

    [Fact]
    public void Description_IsReadOnlyFromTheDeviceThatAnswered()
    {
        var tv = IPAddress.Parse("192.168.1.30");
        Assert.NotNull(NameParser.DescriptionUrl("HTTP/1.1 200 OK\r\nLocation: http://192.168.1.30:1900/d.xml\r\n", tv));
        Assert.Null(NameParser.DescriptionUrl("LOCATION: http://example.com/d.xml", tv));
        Assert.Null(NameParser.DescriptionUrl("LOCATION: file://192.168.1.30/c", tv));
        Assert.Equal(("Living room", "LG OLED55"), NameParser.Description("<root xmlns='urn:x'><device><friendlyName>Living room</friendlyName><manufacturer>LG</manufacturer><modelName>OLED55</modelName></device></root>"));
        Assert.Equal((null, "Acme Box 2"), NameParser.Description("<root><device><manufacturer>Acme</manufacturer><modelName>Acme Box 2</modelName></device></root>"));
        Assert.Equal((null, null), NameParser.Description("<!DOCTYPE a [<!ENTITY b SYSTEM 'file:///c:/x'>]><a>&b;</a>"));
    }

    [Fact]
    public void Kind_NeedsAGoodSign()
    {
        Assert.Equal(DeviceKind.Printer, Guess.Kind(false, false, [80, 9100], "HP", null, null));
        Assert.Equal(DeviceKind.AppleMobile, Guess.Kind(false, false, [62078], null, null, null));
        Assert.Equal(DeviceKind.Router, Guess.Kind(false, true, [80, 445], null, null, null));
        Assert.Equal(DeviceKind.Unknown, Guess.Kind(false, false, [80], "Espressif", null, null));
    }

    [Fact]
    public void Memory_MarksNewDevicesAndKeepsLabels()
    {
        string folder = Directory.CreateTempSubdirectory("lanradar").FullName, file = Path.Combine(folder, "devices.json");
        try
        {
            var day = new DateTime(2026, 1, 1);
            Device D(string mac, string? name = null) => new(mac, IPAddress.Parse("192.168.1.9"), name, null, null, DeviceKind.Unknown, 1, []);
            Assert.Empty(new Memory(file).Store("net", [D("A0:00:00:00:00:01", "tv")], day));
            new Memory(file).Label("net", "A0:00:00:00:00:01", " Salon TV ");
            Assert.Equal(["A0:00:00:00:00:02"], new Memory(file).Store("net", [D("A0:00:00:00:00:01"), D("A0:00:00:00:00:02")], day.AddDays(1)));

            var tv = new Memory(file).Devices("net")["A0:00:00:00:00:01"];
            Assert.Equal(("Salon TV", "tv", day, day.AddDays(1)), (tv.Label, tv.Name, tv.First, tv.Last));
            Assert.Empty(new Memory(file).Devices("other"));

            File.WriteAllText(file, "{ broken");
            Assert.Empty(new Memory(file).Devices("net"));
            Assert.True(File.Exists(file + ".damaged"));
        }
        finally { Directory.Delete(folder, true); }
    }
}
