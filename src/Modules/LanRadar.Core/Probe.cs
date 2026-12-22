using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace LanRadar.Core;

/// <summary>The network side: each function asks one device one thing and gives null when there is no answer.</summary>
internal static class Probe
{
    /// <summary>Ports that help to tell what a device is, or that lead somewhere useful.</summary>
    public static readonly int[] Ports = [22, 80, 443, 445, 554, 631, 3389, 5000, 8009, 8080, 9100, 62078];

    /// <summary>Asks for the hardware address. Works for devices that ignore ping, because the network needs this answer itself.</summary>
    public static string? Mac(IPAddress address, IPAddress from)
    {
        var mac = new byte[8];
        int length = 6;
        if (SendARP(BitConverter.ToUInt32(address.GetAddressBytes()), BitConverter.ToUInt32(from.GetAddressBytes()), mac, ref length) != 0 || length != 6) return null;
        string text = BitConverter.ToString(mac, 0, 6).Replace('-', ':');
        return text == "00:00:00:00:00:00" ? null : text;
    }

    public static async Task<long?> Ping(IPAddress address)
    {
        using var ping = new Ping();
        try { return await ping.SendPingAsync(address, 1000) is { Status: IPStatus.Success } reply ? reply.RoundtripTime : null; }
        catch (PingException) { return null; }
    }

    public static async Task<bool> Open(IPAddress address, int port, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(900);
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try { await socket.ConnectAsync(address, port, limit.Token); return true; }
        catch (Exception e) when (e is SocketException or OperationCanceledException) { return false; }
    }

    public static async Task<string?> DnsName(IPAddress address, CancellationToken ct)
    {
        try
        {
            var lookup = Dns.GetHostEntryAsync(address.ToString(), AddressFamily.InterNetwork, ct);
            _ = lookup.ContinueWith(t => t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default); // may fail after the wait below has ended
            string name = (await lookup.WaitAsync(TimeSpan.FromSeconds(3), ct)).HostName;
            return IPAddress.TryParse(name, out _) ? null : NameParser.HostOnly(name);
        }
        catch (Exception e) when (e is SocketException or TimeoutException or OperationCanceledException) { return null; }
    }

    /// <summary>Sends one question and takes the first answer that comes from the device that was asked.</summary>
    public static async Task<byte[]?> AskUdp(IPAddress address, int port, byte[] question, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(1500);
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        try
        {
            udp.Connect(address, port);
            await udp.SendAsync(question, limit.Token);
            return (await udp.ReceiveAsync(limit.Token)).Buffer;
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException) { return null; }
    }

    /// <summary>TVs, speakers and routers announce themselves over SSDP; the description they point to holds a readable name.</summary>
    public static async Task<Dictionary<IPAddress, (string? Name, string? Model)>> Announced(IPAddress from, CancellationToken ct)
    {
        var urls = new Dictionary<IPAddress, Uri>();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(3500);
        try
        {
            using var udp = new UdpClient(new IPEndPoint(from, 0));
            byte[] question = Encoding.ASCII.GetBytes("M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\nST: upnp:rootdevice\r\n\r\n");
            var group = new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900);
            await udp.SendAsync(question, group, limit.Token);
            await udp.SendAsync(question, group, limit.Token);
            while (urls.Count < 256)
            {
                var answer = await udp.ReceiveAsync(limit.Token);
                var sender = answer.RemoteEndPoint.Address;
                if (LocalNetwork.IsPrivate(sender) && NameParser.DescriptionUrl(Encoding.UTF8.GetString(answer.Buffer), sender) is { } url) urls.TryAdd(sender, url);
            }
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException) { }

        using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false }) { Timeout = TimeSpan.FromSeconds(2), MaxResponseContentBufferSize = 256 * 1024 };
        var found = await Task.WhenAll(urls.Select(async u =>
        {
            try { return (u.Key, Value: NameParser.Description(await http.GetStringAsync(u.Value, ct))); }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or InvalidOperationException) { return (u.Key, Value: ((string?)null, (string?)null)); }
        }));
        return found.ToDictionary(f => f.Key, f => f.Value);
    }

    [DllImport("iphlpapi.dll")]
    private static extern int SendARP(uint destination, uint source, byte[] mac, ref int length);
}
