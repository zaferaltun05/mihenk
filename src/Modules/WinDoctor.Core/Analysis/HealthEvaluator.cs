using WinDoctor.Core.Models;
using WinDoctor.Core.Repair;

namespace WinDoctor.Core.Analysis;

public static class HealthEvaluator
{
    public static IReadOnlyList<FixDefinition> Fixes { get; } =
    [
        new("clean-temp", "Clean temporary files older than 24 hours", "24 saatten eski geçici dosyaları temizle",
            "Delete user %TEMP% files older than 24 hours (skips locked files)",
            "Safely removes stale temporary files from your user TEMP folder while skipping anything currently in use.",
            "Kullanıcı TEMP klasöründeki 24 saatten eski geçici dosyaları güvenle siler; kullanımdaki dosyaları atlar.",
            "Temporary cache files are regenerated automatically by apps as needed.",
            "Geçici önbellek dosyaları gerektiğinde uygulamalar tarafından otomatik yeniden oluşturulur.", false),
        new("flush-dns", "Flush DNS Resolver Cache", "DNS Önbelleğini Temizle",
            RepairOperation.Find("flush-dns").Command,
            "Clears stale DNS cache entries to resolve domain lookup glitches.",
            "Alan adı çözümleme sorunlarını gidermek için eski DNS önbelleğini temizler.",
            "No rollback needed; DNS cache rebuilds automatically.",
            "Geri alma gerekmez; DNS önbelleği otomatik olarak yeniden oluşur.", true),
        new("restore-point", "Create System Restore Point", "Sistem Geri Yükleme Noktası Oluştur",
            RepairOperation.Find("restore-point").Command,
            "Creates a Windows System Restore snapshot before making system repairs.",
            "Sistem onarımlarından önce bir Windows Sistem Geri Yükleme noktası oluşturur.",
            "Manage or remove restore points in System Protection (SystemPropertiesProtection.exe).",
            "Geri yükleme noktalarını Sistem Koruması üzerinden yönetebilirsiniz.", true),
        new("sfc-scan", "Verify System Files (SFC)", "Sistem Dosyalarını Doğrula (SFC)",
            RepairOperation.Find("sfc-scan").Command,
            "Scans protected Windows system files and repairs corrupted ones.",
            "Korumalı Windows sistem dosyalarını tarar ve bozuk olanları onarır.",
            "Repair log is written to C:\\Windows\\Logs\\CBS\\CBS.log.",
            "Onarım günlüğü C:\\Windows\\Logs\\CBS\\CBS.log dosyasına yazılır.", true),
        new("dism-health", "Repair Windows Image (DISM)", "Windows İmajını Onar (DISM)",
            RepairOperation.Find("dism-health").Command,
            "Repairs the Windows component store used by SFC and Windows Update.",
            "SFC ve Windows Update tarafından kullanılan bileşen deposunu onarır.",
            "Log written to C:\\Windows\\Logs\\DISM\\dism.log.",
            "Günlük C:\\Windows\\Logs\\DISM\\dism.log dosyasına yazılır.", true)
    ];

    public static DoctorReport Evaluate(SystemObservations obs, DoctorLanguage lang)
    {
        bool tr = lang == DoctorLanguage.Tr;
        var checks = new List<HealthCheckItem>();
        int score = 100;

        // 1. Disk Space & SMART
        var worstDisk = obs.Disks.OrderBy(d => d.TotalGb > 0 ? d.FreeGb / d.TotalGb : 1.0).FirstOrDefault();
        bool smartBad = obs.Drives.Any(d => d.Health is DriveHealth.Warning or DriveHealth.Unhealthy)
            || obs.Disks.Any(d => d.SmartStatus is not null && !d.SmartStatus.Equals("OK", StringComparison.OrdinalIgnoreCase));
        bool driveHealthRead = obs.Disks.Any(d => d.SmartStatus is not null) || obs.Drives.Count > 0 && obs.Drives.All(d => d.Health != DriveHealth.Unknown);
        if (worstDisk is null)
        {
            checks.Add(new("disk", tr ? "Disk Alanı ve SMART" : "Disk Space & SMART", CheckSeverity.Unknown, "—",
                tr ? "Sabit disk bilgisi okunamadı." : "No fixed drives detected.", null, null));
        }
        else
        {
            double freePct = worstDisk.TotalGb > 0 ? Math.Round(worstDisk.FreeGb / worstDisk.TotalGb * 100.0, 1) : 100;
            if (smartBad || freePct < 7)
            {
                score -= 25;
                checks.Add(new("disk", tr ? "Disk Alanı ve SMART" : "Disk Space & SMART", CheckSeverity.Critical,
                    $"{worstDisk.Name} {worstDisk.FreeGb:0.0} GB ({freePct}%)",
                    smartBad
                        ? (tr ? "SMART disk sağlık uyarısı algılandı! Acil yedekleme önerilir." : "SMART drive health warning detected! Back up important data immediately.")
                        : (tr ? $"{worstDisk.Name} sürücüsünde kritik düzeyde düşük boş alan (%{freePct})." : $"Critically low free space on {worstDisk.Name} ({freePct}%)."),
                    tr ? "Geçici dosyaları temizleyin veya büyük dosyaları harici diske taşıyın." : "Clean temporary files or move large files off the system drive.",
                    "clean-temp"));
            }
            else if (freePct < 15)
            {
                score -= 10;
                checks.Add(new("disk", tr ? "Disk Alanı ve SMART" : "Disk Space & SMART", CheckSeverity.Warning,
                    $"{worstDisk.Name} {worstDisk.FreeGb:0.0} GB ({freePct}%)",
                    tr ? $"{worstDisk.Name} sürücüsünde boş alan azalıyor (%{freePct})." : $"Free space on {worstDisk.Name} is getting low ({freePct}%).",
                    tr ? "Windows güncellemeleri için en az %15 boş alan bırakılması önerilir." : "Keep at least 15% free space for updates and virtual memory.",
                    "clean-temp"));
            }
            else
            {
                checks.Add(new("disk", tr ? "Disk Alanı ve SMART" : "Disk Space & SMART", CheckSeverity.Healthy,
                    $"{worstDisk.FreeGb:0.0} GB ({freePct}%)",
                    driveHealthRead
                        ? (tr ? "Tüm sürücülerde yeterli boş alan var ve disk sağlığı normal." : "All drives have enough free space and report normal health.")
                        : (tr ? "Tüm sürücülerde yeterli boş alan var. Disk sağlığı okunamadı." : "All drives have enough free space. Drive health could not be read."),
                    null, null));
            }
        }

        // 2. Temp Files Bloat
        double reclaimMb = Math.Round(obs.TempFiles.ReclaimableBytes / 1_048_576.0, 1);
        if (reclaimMb >= 500)
        {
            score -= 8;
            checks.Add(new("temp", tr ? "Geçici Dosya Birikimi" : "Temporary Files Cache", CheckSeverity.Warning,
                Size(reclaimMb),
                tr ? $"24 saatten eski {obs.TempFiles.OldFileCount:N0} geçici dosya ({Size(reclaimMb)}) temizlenebilir."
                   : $"{obs.TempFiles.OldFileCount:N0} temporary files older than 24 hours ({Size(reclaimMb)}) can be reclaimed.",
                tr ? "Onaylı geçici dosya temizliğini çalıştırabilirsiniz." : "Run the confirmed Temp Cleanup fix to reclaim space safely.",
                "clean-temp"));
        }
        else
        {
            checks.Add(new("temp", tr ? "Geçici Dosya Birikimi" : "Temporary Files Cache", CheckSeverity.Healthy,
                Size(reclaimMb),
                tr ? "Geçici dosya önbelleği makul boyutta." : "Temporary files cache is within normal limits.",
                null, "clean-temp"));
        }

        // 3. Pending Reboot / Windows Update
        if (obs.RebootProbeState != ProbeState.Available)
        {
            checks.Add(MakeUnavailableCheck("update", tr ? "Windows Update / Yeniden Başlatma" : "Windows Update & Reboot State", obs.RebootProbeState, tr));
        }
        else if (obs.PendingReboot)
        {
            score -= 8;
            checks.Add(new("update", tr ? "Windows Update / Yeniden Başlatma" : "Windows Update & Reboot State", CheckSeverity.Warning,
                tr ? "Yeniden başlatma bekliyor" : "Reboot pending",
                tr ? "Windows bileşen veya güncelleme işlemleri için yeniden başlatma bekliyor." : "Windows has a pending reboot to finalize updates or component changes.",
                tr ? "Güncellemeleri tamamlamak için uygun zamanda bilgisayarı yeniden başlatın." : "Restart Windows when convenient to complete pending updates.",
                null));
        }
        else if (obs.UpdateLogProbeState != ProbeState.Available)
        {
            checks.Add(MakeUnavailableCheck("update", tr ? "Windows Update / Yeniden Başlatma" : "Windows Update & Reboot State", obs.UpdateLogProbeState, tr));
        }
        else if (obs.UpdateFailures.Count > 0)
        {
            score -= 8;
            var names = string.Join(", ", obs.UpdateFailures.Select(f => $"{f.Title} ({f.ErrorCode})"));
            checks.Add(new("update", tr ? "Windows Update / Yeniden Başlatma" : "Windows Update & Reboot State", CheckSeverity.Warning,
                tr ? $"{obs.UpdateFailures.Count} güncelleme yüklenemedi" : $"{obs.UpdateFailures.Count} could not be installed",
                tr ? $"Yüklenemeyen ve sonradan da yüklenmeyen: {names}." : $"Failed and not installed since: {names}.",
                tr ? "Windows Update ya da Microsoft Store üzerinden yeniden deneyin." : "Try again in Windows Update or Microsoft Store.",
                null));
        }
        else
        {
            checks.Add(new("update", tr ? "Windows Update / Yeniden Başlatma" : "Windows Update & Reboot State", CheckSeverity.Healthy,
                tr ? "Sorun kaydı yok" : "No problem recorded",
                tr ? "Bekleyen yeniden başlatma ya da son 14 günden kalan yükleme hatası yok. Yeni güncelleme olup olmadığına bakılmadı."
                   : "No pending restart and no unresolved install failure from the last 14 days. Whether new updates exist was not checked.",
                null, null));
        }

        // 4. Startup Programs
        if (obs.StartupProbeState != ProbeState.Available)
        {
            checks.Add(MakeUnavailableCheck("startup", tr ? "Başlangıç Programları" : "Startup Programs", obs.StartupProbeState, tr));
        }
        else
        {
            int startCount = obs.StartupItems.Count(s => s.Enabled);
            if (startCount > 12)
            {
                score -= 10;
                checks.Add(new("startup", tr ? "Başlangıç Programları" : "Startup Programs", CheckSeverity.Warning,
                    tr ? $"{startCount} program" : $"{startCount} items",
                    tr ? $"Açılışta {startCount} başlangıç girdisi çalışıyor; açılış süresini yavaşlatabilir." : $"{startCount} startup entries detected; may slow down boot time.",
                    tr ? "Gereksizleri Mihenk'in Başlangıç bölümünden kapatın." : "Turn off the ones you do not need under Startup in Mihenk.",
                    null));
            }
            else
            {
                checks.Add(new("startup", tr ? "Başlangıç Programları" : "Startup Programs", CheckSeverity.Healthy,
                    tr ? $"{startCount} program" : $"{startCount} items",
                    tr ? $"Başlangıç uygulama sayısı ({startCount}) normal aralıkta." : $"Startup entry count ({startCount}) is within normal range.",
                    null, null));
            }
        }

        // 5. Driver Issues
        if (obs.DriverProbeState != ProbeState.Available)
        {
            checks.Add(MakeUnavailableCheck("drivers", tr ? "Sürücü ve Aygıt Durumu" : "Drivers & Device Manager", obs.DriverProbeState, tr));
        }
        else if (obs.DriverIssues.Count > 0)
        {
            score -= 18;
            var first = obs.DriverIssues[0];
            checks.Add(new("drivers", tr ? "Sürücü ve Aygıt Durumu" : "Drivers & Device Manager", CheckSeverity.Critical,
                tr ? $"{obs.DriverIssues.Count} aygıt" : $"{obs.DriverIssues.Count} device(s)",
                tr ? $"{obs.DriverIssues.Count} aygıtta hata kodu bildirildi (ör. {first.DeviceName} — Kod {first.ErrorCode})."
                   : $"{obs.DriverIssues.Count} device(s) reported error codes (e.g., {first.DeviceName} — Code {first.ErrorCode}).",
                tr ? "Aygıt Yöneticisi'nde hatalı sürücüyü güncelleyin veya yeniden yükleyin." : "Update or reinstall the affected driver in Device Manager.",
                "sfc-scan"));
        }
        else
        {
            checks.Add(new("drivers", tr ? "Sürücü ve Aygıt Durumu" : "Drivers & Device Manager", CheckSeverity.Healthy,
                tr ? "0 hata" : "0 errors",
                tr ? "Aygıt Yöneticisi'nde hata kodu bildiren sürücü bulunmadı." : "No devices reported ConfigManager error codes.",
                null, null));
        }

        // 6. System errors, last 3 days
        if (obs.EventLogProbeState != ProbeState.Available)
        {
            checks.Add(MakeUnavailableCheck("eventlog", tr ? "Son 3 günün sistem hataları" : "System errors, last 3 days", obs.EventLogProbeState, tr));
        }
        else
        {
            // The number of entries says little: one harmless component can write dozens. Kind and repetition decide.
            var attention = obs.EventGroups.Where(g => g.NeedsAttention).ToList();
            var metric = tr ? $"{obs.CriticalEvents72h} kayıt, {obs.EventGroups.Count} çeşit" : $"{obs.CriticalEvents72h} entries, {obs.EventGroups.Count} kinds";
            if (attention.Count > 0)
            {
                score -= 15;
                var names = string.Join(", ", attention.Select(g => $"{g.Provider} {g.EventId} ({g.Count})"));
                checks.Add(new("eventlog", tr ? "Son 3 günün sistem hataları" : "System errors, last 3 days", CheckSeverity.Warning, metric,
                    tr ? $"Önemli ya da tekrar eden hatalar: {names}." : $"Serious or repeating errors: {names}.",
                    tr ? "Ayrıntılar Mihenk'in Hatalar bölümünde." : "Details are under Errors in Mihenk.", null));
            }
            else
            {
                checks.Add(new("eventlog", tr ? "Son 3 günün sistem hataları" : "System errors, last 3 days", CheckSeverity.Healthy, metric,
                    tr ? "Önemli ya da sık tekrar eden bir hata yok." : "No serious or frequently repeating error.", null, null));
            }
        }

        // 7. Core Services
        if (obs.ServiceProbeState != ProbeState.Available || obs.CoreServices.Count == 0)
        {
            checks.Add(MakeUnavailableCheck("services", tr ? "Temel Windows Hizmetleri" : "Core Windows Services",
                obs.ServiceProbeState == ProbeState.Available ? ProbeState.Unavailable : obs.ServiceProbeState, tr));
        }
        else
        {
            var failed = obs.CoreServices.Where(s => s.NeedsAttention).Select(s => s.DisplayName).ToList();
            var waiting = obs.CoreServices.Where(s => !s.Running && !s.NeedsAttention && !s.Disabled).Select(s => s.DisplayName).ToList();
            if (failed.Count > 0)
            {
                score -= 10;
                checks.Add(new("services", tr ? "Temel Windows Hizmetleri" : "Core Windows Services", CheckSeverity.Warning,
                    tr ? $"{failed.Count} hizmet durmuş" : $"{failed.Count} stopped",
                    tr ? $"Çalışması gereken hizmet durmuş: {string.Join(", ", failed)}." : $"Should be running but is stopped: {string.Join(", ", failed)}.",
                    tr ? "Hizmetler (services.msc) üzerinden başlangıç türünü kontrol edin." : "Verify startup type in Services (services.msc).",
                    null));
            }
            else
            {
                checks.Add(new("services", tr ? "Temel Windows Hizmetleri" : "Core Windows Services", CheckSeverity.Healthy,
                    tr ? "Sorun yok" : "No problems",
                    waiting.Count > 0
                        ? (tr ? $"Gerekince başlayan, şu an çalışmayan: {string.Join(", ", waiting)}. Bu normaldir." : $"Starts when needed, not running now: {string.Join(", ", waiting)}. This is normal.")
                        : (tr ? "Temel Windows hizmetleri normal çalışıyor." : "Core Windows services are operating normally."),
                    null, null));
            }
        }

        score = Math.Clamp(score, 0, 100);
        int verifiedCount = checks.Count(c => c.Severity != CheckSeverity.Unknown);
        var overall = checks.Any(c => c.Severity == CheckSeverity.Critical)
            ? CheckSeverity.Critical
            : checks.Any(c => c.Severity == CheckSeverity.Warning)
                ? CheckSeverity.Warning
                : verifiedCount == 0
                    ? CheckSeverity.Unknown
                    : CheckSeverity.Healthy;

        string headline = overall switch
        {
            CheckSeverity.Healthy => verifiedCount < checks.Count
                ? (tr ? $"Doğrulanan Kontroller Sağlıklı ({verifiedCount}/{checks.Count})" : $"Verified Checks Healthy ({verifiedCount}/{checks.Count})")
                : (tr ? "Windows Sağlığı İyi" : "Windows Health Looks Good"),
            CheckSeverity.Warning => tr ? "Dikkat Edilmesi Gereken Bulgular Var" : "Warnings Found — Review Recommended",
            CheckSeverity.Unknown => tr ? "Sistem Verileri Doğrulanamadı" : "System Probes Could Not Be Verified",
            _ => tr ? "Kritik Sistem Bulguları Tespit Edildi" : "Critical System Issues Detected"
        };

        return new DoctorReport
        {
            ScannedAtUtc = obs.ScannedAtUtc,
            OsVersion = obs.OsVersion,
            HealthScore = verifiedCount == 0 ? 0 : score,
            VerifiedChecks = verifiedCount,
            TotalChecks = checks.Count,
            OverallSeverity = overall,
            Headline = headline,
            Checks = checks,
            AvailableFixes = Fixes
        };
    }

    private static HealthCheckItem MakeUnavailableCheck(string id, string category, ProbeState state, bool tr)
    {
        string metric = state switch
        {
            ProbeState.PermissionDenied => tr ? "Erişim Reddedildi" : "Permission Denied",
            ProbeState.Unavailable => tr ? "Kullanılamıyor" : "Unavailable",
            _ => tr ? "Sorgu Hatası" : "Probe Error"
        };
        string summary = state switch
        {
            ProbeState.PermissionDenied => tr ? "Bu kontrol için yetki yetersiz olduğundan doğrulanamadı (sağlıklı varsayılmaz)." : "Insufficient permissions to verify this check (not assumed healthy).",
            ProbeState.Unavailable => tr ? "Bu sensör/veri kaynağı sistemde kullanılamıyor (doğrulanamadı)." : "This data source is unavailable on this system (not verified).",
            _ => tr ? "Sorgu sırasında hata oluştu; sonuç doğrulanamadı." : "Query failed with an error; status could not be verified."
        };
        return new HealthCheckItem(id, category, CheckSeverity.Unknown, metric, summary,
            state == ProbeState.PermissionDenied ? (tr ? "Tam doğrulama için uygulamayı Yönetici olarak çalıştırabilirsiniz." : "Run as Administrator to verify protected logs/sensors.") : null, null);
    }

    private static string Size(double mb) => mb >= 1024 ? $"{mb / 1024:0.0} GB" : $"{mb:0} MB";

    public static TempObservation InspectTempDirectory(string directoryPath, TimeSpan minAge)
    {
        if (!Directory.Exists(directoryPath))
            return new TempObservation(0, 0, 0, 0);

        int count = 0, oldCount = 0;
        long total = 0, reclaimable = 0;
        var cutoff = DateTime.UtcNow - minAge;

        // FileInfo instances from the enumeration already carry size and dates, so no second disk read per file.
        foreach (var fi in new DirectoryInfo(directoryPath).EnumerateFiles("*", new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true }))
        {
            try
            {
                count++;
                total += fi.Length;
                if (fi.LastWriteTimeUtc <= cutoff)
                {
                    oldCount++;
                    reclaimable += fi.Length;
                }
            }
            catch { }
        }
        return new TempObservation(count, total, oldCount, reclaimable);
    }

    public static TempCleanupResult CleanOldTempFiles(string directoryPath, TimeSpan minAge)
    {
        if (!Directory.Exists(directoryPath))
            return new TempCleanupResult(0, 0, 0);

        int deleted = 0, skipped = 0;
        long freed = 0;
        var cutoff = DateTime.UtcNow - minAge;

        foreach (var file in Directory.EnumerateFiles(directoryPath, "*", new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true }))
        {
            try
            {
                var fi = new FileInfo(file);
                if (fi.LastWriteTimeUtc > cutoff) continue;
                long len = fi.Length;
                fi.Delete();
                deleted++;
                freed += len;
            }
            catch
            {
                skipped++;
            }
        }
        return new TempCleanupResult(deleted, skipped, freed);
    }
}
