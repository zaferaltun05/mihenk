using InternetEvidence.Core.Monitoring;
using InternetEvidence.Core.Probes;
using InternetEvidence.Core.Reports;
using InternetEvidence.Core.Settings;
using InternetEvidence.Core.Storage;

namespace InternetEvidence.Core.Bridge;

/// <summary>Composition root for everything that is not Windows UI.</summary>
public sealed class AppCore : IAsyncDisposable
{
    public Database Db { get; }
    public TargetRepository Targets { get; }
    public MeasurementRepository Measurements { get; }
    public EventRepository Events { get; }
    public RollupRepository Rollups { get; }
    public HistoryRepository History { get; }
    public SettingsRepository SettingsStore { get; }
    public SummaryBuilder Summaries { get; }
    public CsvExporter Csv { get; }
    public ReportModelBuilder Reports { get; }
    public MonitorService Monitor { get; }
    public Func<long> Clock { get; }
    public AppSettings Settings { get; set; }

    public AppCore(string databasePath, Func<long>? clock = null, INetworkInfo? network = null, IPinger? pinger = null, IDnsTransport? dns = null)
    {
        Clock = clock ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        Db = new Database(databasePath);
        Db.Migrate();
        Targets = new TargetRepository(Db);
        Rollups = new RollupRepository(Db);
        Measurements = new MeasurementRepository(Db, Rollups);
        Events = new EventRepository(Db);
        History = new HistoryRepository(Db);
        SettingsStore = new SettingsRepository(Db);
        Settings = SettingsStore.Load();
        Summaries = new SummaryBuilder(Measurements, Events);
        Csv = new CsvExporter(Measurements, Events, Summaries, Targets.AllById);

        var probes = new ProbeRunner(pinger ?? new SystemPinger(), dns ?? new UdpDnsTransport(), new HostResolver());
        Monitor = new MonitorService(
            new MonitorDependencies(network ?? new SystemNetworkInfo(), probes, Targets, Measurements, Events, Rollups, History, Clock),
            Settings);
        Reports = new ReportModelBuilder(Summaries, Measurements, Events, Monitor.ListTargets);
        Monitor.Initialize();
    }

    public async ValueTask DisposeAsync() => await Monitor.DisposeAsync().ConfigureAwait(false);
}
