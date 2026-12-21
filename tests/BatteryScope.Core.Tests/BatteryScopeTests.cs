using BatteryScope.Core.Analysis;
using BatteryScope.Core.Models;
using BatteryScope.Core.Reports;
using BatteryScope.Core.Storage;
using Xunit;

namespace BatteryScope.Core.Tests;

public sealed class BatteryScopeTests
{
    [Fact]
    public void Calculator_HealthyBattery_ComputesHealthWearAndRuntime()
    {
        var snap = new BatterySnapshot
        {
            IsPresent = true,
            SampledAtUtc = DateTimeOffset.UtcNow,
            DesignCapacityMwh = 56000,
            FullChargeCapacityMwh = 50400, // 90.0% health, 10.0% wear
            RemainingCapacityMwh = 25200,
            ChargePercent = 50,
            CycleCount = 142,
            PowerRateMw = -12600, // 12.6W draw -> 2 hours (120 min)
            VoltageMv = 11400,
            IsDischarging = true
        };

        var res = BatteryHealthCalculator.Evaluate(snap, BatteryLanguage.En);
        Assert.Equal(90.0, res.HealthPercent);
        Assert.Equal(10.0, res.WearPercent);
        Assert.Equal(BatteryHealthGrade.Excellent, res.Grade);
        Assert.Equal(120, res.EstimatedMinutesRemaining);
    }

    [Fact]
    public void Calculator_NoBatteryDesktop_ReturnsUnknownWithoutFabricatedNumbers()
    {
        var snap = new BatterySnapshot { IsPresent = false, SampledAtUtc = DateTimeOffset.UtcNow, IsAcOnline = true };
        var res = BatteryHealthCalculator.Evaluate(snap, BatteryLanguage.Tr);

        Assert.Equal(BatteryHealthGrade.Unknown, res.Grade);
        Assert.Null(res.HealthPercent);
        Assert.Null(res.WearPercent);
        Assert.Null(res.EstimatedMinutesRemaining);
        Assert.Contains("pil algılanmadı", res.Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PowerCfgParser_ExtractsMetadataAndCapacityHistory()
    {
        string sampleHtml = """
            <table>
              <tr><td>NAME</td><td>L21M4PC0</td></tr>
              <tr><td>MANUFACTURER</td><td>SMP</td></tr>
              <tr><td>CHEMISTRY</td><td>LiP</td></tr>
              <tr><td>DESIGN CAPACITY</td><td>60,000 mWh</td></tr>
              <tr><td>FULL CHARGE CAPACITY</td><td>52,800 mWh</td></tr>
              <tr><td>CYCLE COUNT</td><td>215</td></tr>
            </table>
            <table>
              <tr><td>2026-01-01 - 2026-01-08</td><td>55,200 mWh</td><td>60,000 mWh</td></tr>
              <tr><td>2026-06-01 - 2026-06-08</td><td>52,800 mWh</td><td>60,000 mWh</td></tr>
            </table>
            """;

        var parsed = PowerCfgReportParser.ParseHtml(sampleHtml);
        Assert.Equal("L21M4PC0", parsed.Name);
        Assert.Equal("SMP", parsed.Manufacturer);
        Assert.Equal("LiP", parsed.Chemistry);
        Assert.Equal(60000, parsed.DesignCapacityMwh);
        Assert.Equal(52800, parsed.FullChargeCapacityMwh);
        Assert.Equal(215, parsed.CycleCount);
        Assert.Equal(2, parsed.History.Count);
        Assert.Equal(55200, parsed.History[0].FullChargeMwh);
    }

    [Fact]
    public void HistoryStore_And_Exporter_RoundTripSamples()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"bs-test-{Guid.NewGuid():N}.jsonl");
        try
        {
            var store = new HistoryStore(tempFile);
            var s = new BatterySnapshot
            {
                IsPresent = true, SampledAtUtc = DateTimeOffset.UtcNow,
                DesignCapacityMwh = 50000, FullChargeCapacityMwh = 44000, ChargePercent = 82
            };
            store.Append(s);
            var list = store.ReadRecent(10);
            Assert.Single(list);
            Assert.Equal(44000, list[0].FullChargeCapacityMwh);

            string csv = BatteryReportExporter.ToCsv(list);
            Assert.Contains("50000,44000", csv);
            string html = BatteryReportExporter.ToHtml(BatteryHealthCalculator.Evaluate(s, BatteryLanguage.En), [], BatteryLanguage.En);
            Assert.Contains("Battery Health Report", html);
        }
        finally { if (File.Exists(tempFile)) File.Delete(tempFile); }
    }

    [Fact]
    public void Calculator_MissingSensors_DoesNotFabricateHealthOrCycles()
    {
        var snap = new BatterySnapshot { IsPresent = true, SampledAtUtc = DateTimeOffset.UtcNow, IsAcOnline = true };
        var res = BatteryHealthCalculator.Evaluate(snap, BatteryLanguage.En);

        Assert.Equal(BatteryHealthGrade.Unknown, res.Grade);
        Assert.Null(res.HealthPercent);
        Assert.Null(res.WearPercent);
        Assert.Null(res.EstimatedMinutesRemaining);
    }

    [Fact]
    public void Calculator_NewBatteryExceedingDesignCapacity_ClampsTo100AndZeroWear()
    {
        var snap = new BatterySnapshot
        {
            IsPresent = true, SampledAtUtc = DateTimeOffset.UtcNow,
            DesignCapacityMwh = 60000, FullChargeCapacityMwh = 61500, RemainingCapacityMwh = 31500,
            PowerRateMw = 30000, IsCharging = true, IsAcOnline = true
        };
        var res = BatteryHealthCalculator.Evaluate(snap, BatteryLanguage.En);

        Assert.Equal(100.0, res.HealthPercent);
        Assert.Equal(0.0, res.WearPercent);
        Assert.Equal(BatteryHealthGrade.Excellent, res.Grade);
        Assert.Equal(60, res.EstimatedMinutesRemaining); // 30000 deficit / 30000 mW = 60 min
    }

    [Fact]
    public void Calculator_CriticallyDegradedBattery_GradesCritical()
    {
        var snap = new BatterySnapshot
        {
            IsPresent = true, SampledAtUtc = DateTimeOffset.UtcNow,
            DesignCapacityMwh = 50000, FullChargeCapacityMwh = 22000, CycleCount = 820, IsDischarging = true
        };
        var res = BatteryHealthCalculator.Evaluate(snap, BatteryLanguage.Tr);
        Assert.Equal(BatteryHealthGrade.Critical, res.Grade);
        Assert.Equal(44.0, res.HealthPercent);
        Assert.Equal(56.0, res.WearPercent);
    }
}
