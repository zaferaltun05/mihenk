using System.Text.Json;
using InternetEvidence.Core.Errors;
using InternetEvidence.Core.Json;
using InternetEvidence.Core.Models;
using InternetEvidence.Core.Settings;

namespace InternetEvidence.Core.Tests;

public class SettingsTests
{
    private static JsonElement Json(string s) => JsonDocument.Parse(s).RootElement;

    [Fact]
    public void Defaults_are_valid() => AppSettings.Default.Validate();

    [Fact]
    public void Patch_updates_only_given_fields()
    {
        var s = AppSettings.Default.ApplyPatch(Json("""{"intervalSec":10,"theme":"dark","language":"tr"}"""));
        Assert.Equal(10, s.IntervalSec);
        Assert.Equal(Theme.Dark, s.Theme);
        Assert.Equal(Language.Tr, s.Language);
        Assert.Equal(AppSettings.Default.TimeoutMs, s.TimeoutMs);
    }

    [Theory]
    [InlineData("""{"intervalSec":0}""", "intervalSec")]
    [InlineData("""{"intervalSec":301}""", "intervalSec")]
    [InlineData("""{"intervalSec":1,"timeoutMs":1000}""", "timeoutMs")]
    [InlineData("""{"timeoutMs":100}""", "timeoutMs")]
    [InlineData("""{"outageConfirmCycles":11}""", "outageConfirmCycles")]
    [InlineData("""{"retentionDays":3}""", "retentionDays")]
    [InlineData("""{"theme":"purple"}""", "theme")]
    [InlineData("""{"intervalSec":"5"}""", "intervalSec")]
    [InlineData("""{"bogus":1}""", "bogus")]
    public void Invalid_patches_report_the_field(string patch, string field)
    {
        var ex = Assert.Throws<AppException>(() => AppSettings.Default.ApplyPatch(Json(patch)));
        Assert.Equal(ErrorCodes.InvalidParams, ex.Code);
        Assert.Equal(field, ex.Field);
    }

    [Fact]
    public void Retention_zero_means_forever()
    {
        var s = AppSettings.Default.ApplyPatch(Json("""{"retentionDays":0}"""));
        Assert.Equal(0, s.RetentionDays);
    }

    [Fact]
    public void Serializes_with_contract_names()
    {
        var json = JsonSerializer.Serialize(AppSettings.Default, JsonDefaults.Options);
        Assert.Contains("\"intervalSec\":5", json);
        Assert.Contains("\"theme\":\"system\"", json);
        var o = JsonSerializer.Serialize(new Outage { Cycles = new OutageCycles { InternetDown = 2 } }, JsonDefaults.Options);
        Assert.Contains("\"internet_down\":2", o);
        Assert.Contains("\"kind\":\"internet\"", o);
        Assert.Contains("\"endTs\":null", o);
        Assert.Contains("\"no_network\"", JsonSerializer.Serialize(ConnectionState.NoNetwork, JsonDefaults.Options));
    }

    [Fact]
    public void Portable_marker_switches_data_dir()
    {
        var exe = Directory.CreateTempSubdirectory().FullName;
        try
        {
            Assert.False(new AppPaths(exe, @"C:\LocalAppData").Portable);
            File.WriteAllText(Path.Combine(exe, AppPaths.PortableMarker), "");
            var p = new AppPaths(exe, @"C:\LocalAppData");
            Assert.True(p.Portable);
            Assert.Equal(Path.Combine(exe, "data"), p.DataDir);
        }
        finally { Directory.Delete(exe, true); }
    }
}
