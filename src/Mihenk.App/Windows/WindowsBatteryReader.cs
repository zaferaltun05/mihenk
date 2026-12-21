using System.Diagnostics;
using System.Management;
using System.Text;
using BatteryScope.Core.Analysis;
using BatteryScope.Core.Models;

namespace Mihenk.App.Windows;

public static class WindowsBatteryReader
{
    public static BatterySnapshot ReadLiveSnapshot()
    {
        var power = SystemInformation.PowerStatus;
        bool hasBattery = (power.BatteryChargeStatus & BatteryChargeStatus.NoSystemBattery) == 0;

        string? deviceName = null, manufacturer = null, chemistry = null;
        int? designCap = null, fullCap = null, remainingCap = null, cycles = null, powerRate = null, voltage = null;
        bool isCharging = (power.BatteryChargeStatus & BatteryChargeStatus.Charging) != 0;
        bool isAcOnline = power.PowerLineStatus == PowerLineStatus.Online;
        bool isDischarging = !isAcOnline && hasBattery;
        double? chargePct = power.BatteryLifePercent <= 1.0f ? Math.Round(power.BatteryLifePercent * 100.0, 1) : null;

        try
        {
            using var sStatic = new ManagementObjectSearcher(@"root\WMI", "SELECT DesignedCapacity, DeviceName, ManufactureName, Chemistry FROM BatteryStaticData");
            foreach (ManagementObject obj in sStatic.Get())
            {
                hasBattery = true;
                designCap = ToNullableInt(obj["DesignedCapacity"]);
                deviceName = obj["DeviceName"]?.ToString()?.Trim();
                manufacturer = obj["ManufactureName"]?.ToString()?.Trim();
                chemistry = DecodeChemistry(obj["Chemistry"]);
                break;
            }
        }
        catch { }

        try
        {
            using var sFull = new ManagementObjectSearcher(@"root\WMI", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity");
            foreach (ManagementObject obj in sFull.Get())
            {
                fullCap = ToNullableInt(obj["FullChargedCapacity"]);
                break;
            }
        }
        catch { }

        try
        {
            using var sCycle = new ManagementObjectSearcher(@"root\WMI", "SELECT CycleCount FROM BatteryCycleCount");
            foreach (ManagementObject obj in sCycle.Get())
            {
                int? c = ToNullableInt(obj["CycleCount"]);
                if (c is > 0) cycles = c;
                break;
            }
        }
        catch { }

        try
        {
            using var sStatus = new ManagementObjectSearcher(@"root\WMI", "SELECT RemainingCapacity, ChargeRate, DischargeRate, Voltage, Charging, Discharging, PowerOnline FROM BatteryStatus");
            foreach (ManagementObject obj in sStatus.Get())
            {
                remainingCap = ToNullableInt(obj["RemainingCapacity"]);
                voltage = ToNullableInt(obj["Voltage"]);
                bool chg = obj["Charging"] is true;
                bool dis = obj["Discharging"] is true;
                if (obj["PowerOnline"] is bool po) isAcOnline = po;
                isCharging = chg;
                isDischarging = dis;

                int? chgRate = ToNullableInt(obj["ChargeRate"]);
                int? disRate = ToNullableInt(obj["DischargeRate"]);
                if (chg && chgRate is > 0) powerRate = chgRate;
                else if (dis && disRate is > 0) powerRate = -disRate;
                else powerRate = 0;
                break;
            }
        }
        catch { }

        if (chargePct is null && remainingCap is >= 0 && fullCap is > 0)
        {
            chargePct = Math.Round(Math.Min(100.0, (double)remainingCap.Value / fullCap.Value * 100.0), 1);
        }

        return new BatterySnapshot
        {
            IsPresent = hasBattery,
            SampledAtUtc = DateTimeOffset.UtcNow,
            DeviceName = string.IsNullOrWhiteSpace(deviceName) ? null : deviceName,
            Manufacturer = string.IsNullOrWhiteSpace(manufacturer) ? null : manufacturer,
            Chemistry = chemistry,
            DesignCapacityMwh = designCap is > 0 ? designCap : null,
            FullChargeCapacityMwh = fullCap is > 0 ? fullCap : null,
            RemainingCapacityMwh = remainingCap is >= 0 ? remainingCap : null,
            ChargePercent = chargePct,
            CycleCount = cycles,
            PowerRateMw = powerRate,
            VoltageMv = voltage is > 0 ? voltage : null,
            IsCharging = isCharging,
            IsDischarging = isDischarging,
            IsAcOnline = isAcOnline
        };
    }

    public static PowerCfgParsedReport? TryReadPowerCfgHistory()
    {
        string tempHtml = Path.Combine(Path.GetTempPath(), $"batteryscope-{Guid.NewGuid():N}.html");
        try
        {
            using var proc = Process.Start(new ProcessStartInfo("powercfg", $"/batteryreport /output \"{tempHtml}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            proc?.WaitForExit(8000);
            if (File.Exists(tempHtml))
            {
                string html = File.ReadAllText(tempHtml, Encoding.UTF8);
                return PowerCfgReportParser.ParseHtml(html);
            }
        }
        catch { }
        finally
        {
            try { if (File.Exists(tempHtml)) File.Delete(tempHtml); } catch { }
        }
        return null;
    }

    private static int? ToNullableInt(object? val)
    {
        if (val is null) return null;
        try
        {
            long n = Convert.ToInt64(val);
            if (n < 0 || n > 10_000_000) return null; // filter uint.MaxValue sentinel (0xFFFFFFFF)
            return (int)n;
        }
        catch { return null; }
    }

    private static string? DecodeChemistry(object? val)
    {
        if (val is byte[] bytes && bytes.Length > 0)
        {
            string s = Encoding.ASCII.GetString(bytes).Trim('\0', ' ');
            return string.IsNullOrWhiteSpace(s) ? null : s;
        }
        return val?.ToString()?.Trim();
    }
}
