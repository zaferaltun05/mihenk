namespace WinDoctor.Core.Analysis;

public enum EventWeight { Noise, Normal, Serious, Unknown }

/// <summary>Errors of one kind. Tr and En hold the plain explanation, or null when the event is not a known one.</summary>
public sealed record EventGroup(string Provider, int EventId, int Count, DateTimeOffset Last, string Message, EventWeight Weight, string? Tr, string? En)
{
    /// <summary>Serious at any count; anything else only when it keeps coming back. Known noise never counts.</summary>
    public bool NeedsAttention => Weight == EventWeight.Serious || Weight != EventWeight.Noise && Count >= RepeatLimit;
    public const int RepeatLimit = 5;
}

/// <summary>Short explanations for common system events whose meaning is documented by Windows itself.</summary>
public static class KnownEvents
{
    private const string BackUpTr = "Önemli dosyalarını yedekle, sonra diskin üreticisinin test programıyla diski kontrol et.";
    private const string BackUpEn = "Back up your important files, then check the drive with the test program of its maker.";

    private static readonly Dictionary<(string, int), (EventWeight Weight, string Tr, string En)> Known = new()
    {
        [("Microsoft-Windows-DistributedCOM", 10016)] = (EventWeight.Noise,
            "Windows'un kendi bileşenleri arasındaki bir izin kaydı. Microsoft bunun zararsız olduğunu söylüyor. Bir şey yapman gerekmez.",
            "A permission entry between components of Windows itself. Microsoft states that it is harmless. Nothing to do."),
        [("Microsoft-Windows-DistributedCOM", 10010)] = (EventWeight.Noise,
            "Arka planda başlatılmak istenen bir bileşen süresinde yanıt vermedi. Bir program açılmıyorsa ya da takılıyorsa bilgisayarı yeniden başlat. Yoksa bir şey yapman gerekmez.",
            "A component that was asked to start in the background did not answer in time. If a program does not open or hangs, restart the computer. Otherwise there is nothing to do."),
        [("Microsoft-Windows-WindowsUpdateClient", 20)] = (EventWeight.Normal,
            "Bir güncelleme yüklenemedi. Hâlâ yüklenmemiş olanlar Kontroller'deki Windows güncellemeleri satırında görünür.",
            "An update could not be installed. Those still not installed are listed under Windows updates in Checks."),
        [("Microsoft-Windows-Kernel-Power", 41)] = (EventWeight.Serious,
            "Bilgisayar düzgün kapanmadan yeniden başladı. Elektrik kesintisi, donma ya da güç düğmesine uzun basmak buna yol açar. Sen kapatmadıysan ve tekrar ediyorsa güç bağlantısını ve ısınmayı kontrol et.",
            "The computer restarted without shutting down properly. A power cut, a freeze or holding the power button does this. If it was not you and it repeats, check the power supply and the temperature."),
        [("EventLog", 6008)] = (EventWeight.Serious,
            "Önceki kapanış beklenmedikti: bilgisayar düzgün kapatılmadan durdu. Tekrar ediyorsa güç bağlantısını ve ısınmayı kontrol et.",
            "The previous shutdown was unexpected: the computer stopped without shutting down. If it repeats, check the power supply and the temperature."),
        [("Microsoft-Windows-WER-SystemErrorReporting", 1001)] = (EventWeight.Serious,
            "Windows mavi ekran vererek yeniden başladı. İletideki durma kodu nedeni aramak için kullanılır. Yakın zamanda takılan donanımı ya da yüklenen sürücüyü gözden geçir.",
            "Windows restarted after a blue screen. The stop code in the message is what to search for. Review hardware or drivers added recently."),
        [("disk", 7)] = (EventWeight.Serious, "Diskte bozuk bir bölge var. " + BackUpTr, "The drive has a bad block. " + BackUpEn),
        [("Microsoft-Windows-Ntfs", 55)] = (EventWeight.Serious,
            "Bir sürücünün dosya sisteminde bozulma bulundu. Önemli dosyalarını yedekle, sonra sürücünün Özellikler, Araçlar bölümünden hata denetimini çalıştır.",
            "Damage was found in the file system of a drive. Back up your important files, then run error checking under Properties, Tools of that drive."),
        [("Ntfs", 55)] = (EventWeight.Serious,
            "Bir sürücünün dosya sisteminde bozulma bulundu. Önemli dosyalarını yedekle, sonra sürücünün Özellikler, Araçlar bölümünden hata denetimini çalıştır.",
            "Damage was found in the file system of a drive. Back up your important files, then run error checking under Properties, Tools of that drive."),
        [("Microsoft-Windows-WHEA-Logger", 18)] = (EventWeight.Serious,
            "İşlemci, bellek ya da anakart düzeyinde ağır bir donanım hatası bildirildi. Hız aşırtma varsa kapat. Tekrar ediyorsa bilgisayarı servise göster.",
            "A fatal hardware error was reported at the level of processor, memory or mainboard. Turn off any overclocking. If it repeats, have the computer checked."),
        [("Volsnap", 25)] = (EventWeight.Normal,
            "Windows, yer ayıramadığı için bir sürücünün gölge kopyalarını sildi. Geri yükleme noktaları da gölge kopyalarda durur, eskileri gitmiş olabilir. Sürücüde yer aç, istersen yeni bir geri yükleme noktası oluştur.",
            "Windows deleted the shadow copies of a drive because their storage could not grow in time. Restore points are kept there too, so older ones may be gone. Free some space and create a new restore point if you want one."),
        [("Service Control Manager", 7000)] = Service("Bir hizmet başlatılamadı.", "A service could not start."),
        [("Service Control Manager", 7009)] = Service("Bir hizmet başlarken süresinde yanıt vermedi.", "A service did not answer in time while starting."),
        [("Service Control Manager", 7023)] = Service("Bir hizmet hata vererek durdu.", "A service stopped with an error."),
        [("Service Control Manager", 7031)] = Service("Bir hizmet beklenmedik biçimde kapandı.", "A service ended unexpectedly."),
        [("Service Control Manager", 7034)] = Service("Bir hizmet beklenmedik biçimde kapandı.", "A service ended unexpectedly."),
    };

    private static (EventWeight, string, string) Service(string tr, string en) => (EventWeight.Normal,
        tr + " Adı aşağıdaki iletide yazar. O hizmetin programında sorun yaşıyorsan programı güncelle ya da yeniden kur. Yaşamıyorsan bir şey yapman gerekmez.",
        en + " Its name is in the message below. If you have trouble with the program it belongs to, update or reinstall it. Otherwise there is nothing to do.");

    public static EventGroup Describe(string provider, int id, int count, DateTimeOffset last, string message) =>
        Known.TryGetValue((provider, id), out var k)
            ? new(provider, id, count, last, message, k.Weight, k.Tr, k.En)
            : new(provider, id, count, last, message, EventWeight.Unknown, null, null);

    /// <summary>Attention first, then by how often; noise last.</summary>
    public static IReadOnlyList<EventGroup> Order(IEnumerable<EventGroup> groups) =>
        [.. groups.OrderByDescending(g => g.NeedsAttention).ThenBy(g => g.Weight == EventWeight.Noise).ThenByDescending(g => g.Count).ThenByDescending(g => g.Last)];
}
