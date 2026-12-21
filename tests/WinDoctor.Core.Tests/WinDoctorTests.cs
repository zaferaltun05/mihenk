using WinDoctor.Core.Analysis;
using WinDoctor.Core.Models;
using WinDoctor.Core.Reports;
using Xunit;

namespace WinDoctor.Core.Tests;

public sealed class WinDoctorTests
{
    private static SystemObservations HealthyObs() => new()
    {
        ScannedAtUtc = DateTimeOffset.UtcNow,
        OsVersion = "Microsoft Windows 11 Pro 10.0.26100",
        Disks = [new("C:\\", "NTFS", 500, 220, "OK")],
        TempFiles = new(120, 45_000_000, 20, 12_000_000),
        StartupItems = [new("OneDrive", "HKCU", "onedrive.exe")],
        PendingReboot = false,
        CriticalEvents72h = 1,
        DriverIssues = [],
        CoreServices = [new("wuauserv", "Windows Update", "Running"), new("Dnscache", "DNS Client", "Running")]
    };

    [Fact]
    public void HealthEvaluator_HealthySystem_Scores100AndNoCriticalFindings()
    {
        var rep = HealthEvaluator.Evaluate(HealthyObs(), DoctorLanguage.En);
        Assert.Equal(100, rep.HealthScore);
        Assert.Equal(CheckSeverity.Healthy, rep.OverallSeverity);
        Assert.Equal(7, rep.Checks.Count);
    }

    [Fact]
    public void HealthEvaluator_CriticalDiskAndDriverIssues_DropsScoreAndSuggestsFixes()
    {
        var obs = HealthyObs() with
        {
            Disks = [new("C:\\", "NTFS", 250, 10, "Pred Fail")],
            DriverIssues = [new("USB Controller", 43, "Code 43")],
            PendingReboot = true,
            CriticalEvents72h = 18
        };

        var rep = HealthEvaluator.Evaluate(obs, DoctorLanguage.Tr);
        Assert.Equal(CheckSeverity.Critical, rep.OverallSeverity);
        Assert.True(rep.HealthScore < 50);
        Assert.Contains(rep.Checks, c => c.Id == "disk" && c.Severity == CheckSeverity.Critical);
        Assert.Contains(rep.Checks, c => c.Id == "drivers" && c.Severity == CheckSeverity.Critical);

        string html = DoctorReportExporter.ToHtml(rep, DoctorLanguage.Tr);
        Assert.Contains("lang=\"tr\"", html);
        Assert.Contains("Mihenk", html);
    }

    [Theory]
    [InlineData(true, false, CheckSeverity.Healthy)]  // manual or trigger start: stopped is normal
    [InlineData(false, false, CheckSeverity.Warning)] // automatic, yet stopped
    [InlineData(false, true, CheckSeverity.Warning)]  // turned off
    public void HealthEvaluator_StoppedService_WarnsOnlyWhenItShouldRun(bool onDemand, bool disabled, CheckSeverity expected)
    {
        var obs = HealthyObs() with { CoreServices = [new("wuauserv", "Windows Update", "Stopped", onDemand, disabled)] };
        var check = HealthEvaluator.Evaluate(obs, DoctorLanguage.En).Checks.Single(c => c.Id == "services");
        Assert.Equal(expected, check.Severity);
        Assert.Contains("Windows Update", check.Summary);
    }

    [Fact]
    public void CleanOldTempFiles_DeletesOnlyOldFilesAndPreservesFreshFiles()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"wd-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmp);
        try
        {
            string oldFile = Path.Combine(tmp, "stale.tmp");
            string newFile = Path.Combine(tmp, "active.tmp");
            File.WriteAllText(oldFile, new string('x', 4096));
            File.WriteAllText(newFile, "keep-me");
            File.SetLastWriteTimeUtc(oldFile, DateTime.UtcNow.AddHours(-48));

            var preview = HealthEvaluator.InspectTempDirectory(tmp, TimeSpan.FromHours(24));
            Assert.Equal(2, preview.FileCount);
            Assert.Equal(1, preview.OldFileCount);
            Assert.Equal(4096, preview.ReclaimableBytes);

            var clean = HealthEvaluator.CleanOldTempFiles(tmp, TimeSpan.FromHours(24));
            Assert.Equal(1, clean.DeletedFiles);
            Assert.False(File.Exists(oldFile));
            Assert.True(File.Exists(newFile));
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        }
    }

    [Fact]
    public void HealthEvaluator_FailedOrDeniedProbes_AreReportedUnknownNeverHealthy()
    {
        var obs = HealthyObs() with
        {
            StartupProbeState = ProbeState.PermissionDenied,
            RebootProbeState = ProbeState.Error,
            EventLogProbeState = ProbeState.PermissionDenied,
            DriverProbeState = ProbeState.Error,
            ServiceProbeState = ProbeState.Unavailable,
            CoreServices = []
        };

        var rep = HealthEvaluator.Evaluate(obs, DoctorLanguage.En);
        Assert.Equal(2, rep.VerifiedChecks);
        Assert.Equal(7, rep.TotalChecks);
        Assert.Equal(CheckSeverity.Unknown, rep.Checks.Single(c => c.Id == "startup").Severity);
        Assert.Equal(CheckSeverity.Unknown, rep.Checks.Single(c => c.Id == "update").Severity);
        Assert.Equal(CheckSeverity.Unknown, rep.Checks.Single(c => c.Id == "eventlog").Severity);
        Assert.Equal(CheckSeverity.Unknown, rep.Checks.Single(c => c.Id == "drivers").Severity);
        Assert.Equal(CheckSeverity.Unknown, rep.Checks.Single(c => c.Id == "services").Severity);
        Assert.Contains("2/7", rep.Headline);
    }
}
