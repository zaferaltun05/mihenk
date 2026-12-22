using System.Net;

namespace LanRadar.Core;

public enum DeviceKind { Unknown, ThisComputer, Router, Computer, AppleMobile, TvOrCast, Printer, Camera, Storage }

/// <param name="Mac">Hardware address in the form AA:BB:CC:DD:EE:FF.</param>
/// <param name="Name">The name the device gives itself, or null.</param>
/// <param name="Ports">Open TCP ports out of the short list in <see cref="Probe.Ports"/>.</param>
public sealed record Device(string Mac, IPAddress Address, string? Name, string? Model, string? Vendor, DeviceKind Kind, long? PingMs, IReadOnlyList<int> Ports)
{
    /// <summary>Phones and new computers make up an address per network; it says nothing about the maker and can change.</summary>
    public bool RandomMac => (Convert.ToByte(Mac[..2], 16) & 2) != 0;
}

public static class Guess
{
    /// <summary>What the device probably is, from open ports and names. Unknown when there is no good sign.</summary>
    public static DeviceKind Kind(bool self, bool gateway, IReadOnlyList<int> ports, string? vendor, string? name, string? model)
    {
        if (self) return DeviceKind.ThisComputer;
        if (gateway) return DeviceKind.Router;
        string text = $"{name} {model}".ToLowerInvariant();
        var parts = text.Split([' ', '-', '_', '.', '(', ')', '[', ']', '\''], StringSplitOptions.RemoveEmptyEntries);
        // Short words must stand alone: "nas" is not in "nasa".
        bool Says(params string[] words) => words.Any(w => w.Length <= 4 ? parts.Contains(w) : text.Contains(w));
        if (ports.Contains(9100) || ports.Contains(631) || Says("printer", "laserjet", "officejet", "deskjet", "ecotank")) return DeviceKind.Printer;
        if (ports.Contains(62078) || Says("iphone", "ipad")) return DeviceKind.AppleMobile;
        if (Says("nas", "diskstation", "readynas")) return DeviceKind.Storage;
        if (ports.Contains(8009) || Says("tv", "chromecast", "roku", "bravia", "webos")) return DeviceKind.TvOrCast;
        if (ports.Contains(554) || Says("camera", "ipcam") || Contains(vendor, "hikvision", "dahua", "reolink")) return DeviceKind.Camera;
        if (ports.Contains(3389) || ports.Contains(445) || Says("desktop-", "laptop", "macbook", "imac")) return DeviceKind.Computer;
        return DeviceKind.Unknown;
    }

    private static bool Contains(string? value, params string[] words) => value is not null && words.Any(w => value.Contains(w, StringComparison.OrdinalIgnoreCase));
}
