using System.IO.Compression;
using HelpdeskKit.Core.Bundle;
using HelpdeskKit.Core.Models;
using HelpdeskKit.Core.Privacy;
using Xunit;

namespace HelpdeskKit.Core.Tests;

public sealed class HelpdeskKitTests
{
    private static SystemSnapshot SampleSnapshot() => new()
    {
        CollectedAtUtc = DateTimeOffset.UtcNow,
        OsDescription = "Microsoft Windows 11 Pro 10.0.26100",
        OsArchitecture = "X64",
        MachineName = "WORKSTATION-42",
        UserName = "alice.smith",
        UptimeFormatted = "2d 4h 15m",
        ProcessorCount = 16,
        DotNetVersion = "10.0.11",
        Drives = [new("C:\\", "NTFS", 512.0, 210.5, 58.9)],
        Adapters = [new("Wi-Fi", "Wireless80211", "Up", "192.168.1.44", "AA:BB:CC:DD:EE:FF", "192.168.1.1")],
        DnsServers = ["192.168.1.1", "1.1.1.1"],
        ActiveProxy = null
    };

    [Fact]
    public void PrivacyMasker_DefaultOptions_MasksAllPiiAndPreservesPublicDns()
    {
        var masked = PrivacyMasker.Apply(SampleSnapshot(), new MaskingOptions());

        Assert.Equal("[REDACTED-USER]", masked.UserName);
        Assert.Equal("[REDACTED-HOST]", masked.MachineName);
        Assert.Equal("192.168.x.x", masked.Adapters[0].Ipv4);
        Assert.Equal("192.168.x.x", masked.Adapters[0].Gateway);
        Assert.Equal("XX:XX:XX:XX:XX:XX", masked.Adapters[0].Mac);
        Assert.Contains("192.168.x.x", masked.DnsServers);
        Assert.Contains("1.1.1.1", masked.DnsServers);
    }

    [Fact]
    public void SupportBundleBuilder_CreatesValidZipWithMaskedFiles()
    {
        string zipPath = Path.Combine(Path.GetTempPath(), $"hk-test-{Guid.NewGuid():N}.zip");
        try
        {
            var raw = SampleSnapshot();
            var mask = new MaskingOptions();
            SupportBundleBuilder.CreateZipBundle(zipPath, raw, mask, KitLanguage.Tr, "Host WORKSTATION-42 IP 10.0.5.9 MAC AA:BB:CC:DD:EE:FF");

            Assert.True(File.Exists(zipPath));
            using var zip = ZipFile.OpenRead(zipPath);
            var names = zip.Entries.Select(e => e.Name).ToList();
            Assert.Contains("summary.txt", names);
            Assert.Contains("system-info.json", names);
            Assert.Contains("report.html", names);
            Assert.Contains("action-output.log", names);

            using var sr = new StreamReader(zip.GetEntry("summary.txt")!.Open());
            string txt = sr.ReadToEnd();
            Assert.DoesNotContain("alice.smith", txt);
            Assert.DoesNotContain("WORKSTATION-42", txt);
            Assert.DoesNotContain("AA:BB:CC:DD:EE:FF", txt);
            Assert.Contains("[REDACTED-USER]", txt);
        }
        finally
        {
            if (File.Exists(zipPath)) File.Delete(zipPath);
        }
    }

    [Fact]
    public void PrivacyMasker_OptOut_PreservesRawValues_AndMasksCgnatInLogs()
    {
        var raw = SampleSnapshot();
        var unmasked = PrivacyMasker.Apply(raw, new MaskingOptions
        {
            MaskUserName = false, MaskMachineName = false, MaskPrivateIps = false, MaskMacAddresses = false
        });
        Assert.Equal("alice.smith", unmasked.UserName);
        Assert.Equal("WORKSTATION-42", unmasked.MachineName);

        string maskedLog = PrivacyMasker.MaskText("Tailscale 100.97.44.12 user alice.smith", new MaskingOptions(), "alice.smith", "WORKSTATION-42");
        Assert.Contains("100.97.x.x", maskedLog);
        Assert.DoesNotContain("alice.smith", maskedLog);
    }

    [Fact]
    public void SupportBundleBuilder_ManifestPreviewReflectsActionLogPresence()
    {
        var raw = SampleSnapshot();
        var withoutLog = SupportBundleBuilder.PreviewManifest(raw, new MaskingOptions(), KitLanguage.En, null);
        Assert.Equal(3, withoutLog.Count);

        var withLog = SupportBundleBuilder.PreviewManifest(raw, new MaskingOptions(), KitLanguage.Tr, "ipconfig output");
        Assert.Equal(4, withLog.Count);
        Assert.Contains(withLog, m => m.FileName == "action-output.log");
    }

    [Fact]
    public void PrivacyMasker_RedactsIpv6TokensAndWindowsUserPaths()
    {
        string raw = @"Path C:\Users\jdoe\AppData ip fe80::1a2b:3c4d:5e6f%12 auth Bearer eyJhbGciOiJIUzI1NiJ9.abc";
        string masked = PrivacyMasker.MaskText(raw, new MaskingOptions(), "jdoe", "HOST-01");
        Assert.DoesNotContain("jdoe", masked);
        Assert.DoesNotContain("fe80::1a2b", masked);
        Assert.DoesNotContain("eyJhbGci", masked);
        Assert.Contains(@"C:\Users\[REDACTED-USER]\AppData", masked);
        Assert.Contains("[REDACTED-IPV6]", masked);
        Assert.Contains("[REDACTED-TOKEN]", masked);
    }
}
