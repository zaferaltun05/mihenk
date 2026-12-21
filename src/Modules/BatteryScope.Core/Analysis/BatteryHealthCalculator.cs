using BatteryScope.Core.Models;

namespace BatteryScope.Core.Analysis;

public static class BatteryHealthCalculator
{
    public static BatteryAssessment Evaluate(BatterySnapshot s, BatteryLanguage lang)
    {
        bool tr = lang == BatteryLanguage.Tr;

        if (!s.IsPresent)
        {
            return new BatteryAssessment
            {
                Snapshot = s,
                Grade = BatteryHealthGrade.Unknown,
                GradeLabel = tr ? "Pil Bulunamadı" : "No Battery",
                PowerStateLabel = tr ? "AC Güç (Masaüstü)" : "AC Power (Desktop)",
                Summary = tr
                    ? "Bu cihazda dahili pil algılanmadı. Masaüstü bilgisayarlarda veya pili sökülmüş cihazlarda bu durum normaldir."
                    : "No internal battery was detected on this system. This is normal for desktop PCs or devices running without a battery.",
                Insights =
                [
                    tr ? "WMI pil sensörleri yanıt vermedi (pil takılı değil)." : "WMI battery sensors reported no installed battery."
                ]
            };
        }

        double? healthPct = null;
        double? wearPct = null;
        if (s.DesignCapacityMwh is > 0 && s.FullChargeCapacityMwh is > 0)
        {
            healthPct = Math.Round(Math.Min(100.0, (double)s.FullChargeCapacityMwh.Value / s.DesignCapacityMwh.Value * 100.0), 1);
            wearPct = Math.Round(Math.Max(0.0, 100.0 - healthPct.Value), 1);
        }

        int? estMinutes = null;
        if (s.IsDischarging && s.RemainingCapacityMwh is > 0 && s.PowerRateMw is < 0)
        {
            double drawMw = Math.Abs(s.PowerRateMw.Value);
            if (drawMw >= 500) // ignore noise below 0.5W
            {
                estMinutes = (int)Math.Round((s.RemainingCapacityMwh.Value / drawMw) * 60.0);
            }
        }
        else if (s.IsCharging && s.FullChargeCapacityMwh is > 0 && s.RemainingCapacityMwh is >= 0 && s.PowerRateMw is > 500)
        {
            int deficit = Math.Max(0, s.FullChargeCapacityMwh.Value - s.RemainingCapacityMwh.Value);
            estMinutes = (int)Math.Round((deficit / (double)s.PowerRateMw.Value) * 60.0);
        }

        var grade = healthPct switch
        {
            >= 90 => BatteryHealthGrade.Excellent,
            >= 80 => BatteryHealthGrade.Good,
            >= 65 => BatteryHealthGrade.Fair,
            >= 50 => BatteryHealthGrade.Degraded,
            > 0 => BatteryHealthGrade.Critical,
            _ => BatteryHealthGrade.Unknown
        };

        string gradeLabel = grade switch
        {
            BatteryHealthGrade.Excellent => tr ? "Mükemmel" : "Excellent",
            BatteryHealthGrade.Good => tr ? "İyi" : "Good",
            BatteryHealthGrade.Fair => tr ? "Orta" : "Fair",
            BatteryHealthGrade.Degraded => tr ? "Aşınmış" : "Degraded",
            BatteryHealthGrade.Critical => tr ? "Kritik" : "Critical",
            _ => tr ? "Bilinmiyor" : "Unknown"
        };

        string powerState = s.IsCharging
            ? (tr ? "Şarj Oluyor" : "Charging")
            : s.IsDischarging
                ? (tr ? "Pilde Çalışıyor" : "Discharging")
                : s.IsAcOnline
                    ? (tr ? "Prize Takılı (Dolu / Beklemede)" : "Plugged In (Full / Idle)")
                    : (tr ? "Bilinmiyor" : "Unknown");

        var insights = new List<string>();
        if (healthPct.HasValue && wearPct.HasValue)
        {
            insights.Add(tr
                ? $"Pil orijinal tasarım kapasitesinin %{healthPct.Value:0.#} kadarını koruyor (aşınma: %{wearPct.Value:0.#})."
                : $"Battery retains {healthPct.Value:0.#}% of its original design capacity ({wearPct.Value:0.#}% wear).");
        }
        else
        {
            insights.Add(tr
                ? "Donanım tasarım/tam şarj kapasitesini bildirmedi; sağlık yüzdesi tahmin edilmiyor."
                : "Hardware did not report design/full-charge capacity; health percentage is not estimated.");
        }

        if (s.CycleCount is > 0)
        {
            insights.Add(s.CycleCount > 500
                ? (tr ? $"Yüksek döngü sayısı ({s.CycleCount}). Lityum piller genellikle 500–800 döngü sonrası belirgin aşınma gösterir." : $"High cycle count ({s.CycleCount}). Lithium batteries typically show noticeable wear after 500–800 cycles.")
                : (tr ? $"Şarj döngüsü sayısı ({s.CycleCount}) normal aralıkta." : $"Charge cycle count ({s.CycleCount}) is within normal range."));
        }
        else
        {
            insights.Add(tr
                ? "Döngü sayısı pil denetleyicisi tarafından raporlanmıyor."
                : "Cycle count is not reported by this battery controller.");
        }

        if (s.PowerRateMw is < -25000)
        {
            insights.Add(tr
                ? $"Anlık güç tüketimi yüksek ({Math.Abs(s.PowerRateMw.Value) / 1000.0:0.0} W). Ekran parlaklığını veya arka plan yükünü kontrol edin."
                : $"High live power draw ({Math.Abs(s.PowerRateMw.Value) / 1000.0:0.0} W). Check screen brightness or heavy background tasks.");
        }

        if (grade is BatteryHealthGrade.Degraded or BatteryHealthGrade.Critical)
        {
            insights.Add(tr
                ? "Kapasite kaybı belirgin düzeyde; yoğun mobil kullanım için pil değişimi değerlendirilebilir."
                : "Noticeable capacity loss; consider battery replacement if you rely on unplugged runtime.");
        }

        string summary = healthPct.HasValue
            ? (tr ? $"Pil sağlığı %{healthPct.Value:0.#} ({gradeLabel}). {powerState}." : $"Battery health is {healthPct.Value:0.#}% ({gradeLabel}). {powerState}.")
            : (tr ? $"Pil algılandı ({powerState}), ancak kapasite verisi donanım tarafından sağlanmadı." : $"Battery detected ({powerState}), but capacity metrics were not exposed by hardware.");

        return new BatteryAssessment
        {
            Snapshot = s,
            HealthPercent = healthPct,
            WearPercent = wearPct,
            EstimatedMinutesRemaining = estMinutes,
            Grade = grade,
            GradeLabel = gradeLabel,
            PowerStateLabel = powerState,
            Summary = summary,
            Insights = insights
        };
    }
}
