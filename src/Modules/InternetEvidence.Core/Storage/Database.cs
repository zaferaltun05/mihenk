using Microsoft.Data.Sqlite;

namespace InternetEvidence.Core.Storage;

/// <summary>Owns the SQLite file: connection factory and schema migrations (PRAGMA user_version).</summary>
public sealed class Database
{
    public const int SchemaVersion = 1;

    private readonly string _connectionString;

    public string Path { get; }

    public Database(string path)
    {
        Path = path;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = true,
        }.ToString();
    }

    public SqliteConnection Open()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000; PRAGMA synchronous = NORMAL;";
        cmd.ExecuteNonQuery();
        return c;
    }

    /// <summary>Creates or upgrades the schema and seeds built-in targets. Idempotent.</summary>
    public void Migrate()
    {
        using var c = Open();
        Exec(c, "PRAGMA journal_mode = WAL;");
        var version = Convert.ToInt32(Scalar(c, "PRAGMA user_version;"));
        if (version > SchemaVersion)
            throw new InvalidOperationException($"Database schema v{version} is newer than this app (v{SchemaVersion}).");

        if (version < 1)
        {
            using var tx = c.BeginTransaction();
            Exec(c, SchemaV1, tx);
            Exec(c, SeedV1, tx);
            Exec(c, "PRAGMA user_version = 1;", tx);
            tx.Commit();
        }
    }

    internal static void Exec(SqliteConnection c, string sql, SqliteTransaction? tx = null)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    internal static object? Scalar(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    private const string SchemaV1 = """
        CREATE TABLE targets (
          id INTEGER PRIMARY KEY,
          kind TEXT NOT NULL CHECK (kind IN ('gateway','icmp','dns')),
          label TEXT NOT NULL,
          host TEXT,
          dns_query_name TEXT,
          enabled INTEGER NOT NULL DEFAULT 1,
          builtin INTEGER NOT NULL DEFAULT 0,
          sort_order INTEGER NOT NULL DEFAULT 0,
          deleted INTEGER NOT NULL DEFAULT 0
        );

        CREATE TABLE cycles (
          ts INTEGER PRIMARY KEY,
          state TEXT NOT NULL,
          gateway_status TEXT NOT NULL,
          interval_ms INTEGER NOT NULL
        );

        CREATE TABLE samples (
          ts INTEGER NOT NULL,
          target_id INTEGER NOT NULL REFERENCES targets(id),
          ok INTEGER NOT NULL,
          rtt_ms REAL,
          error TEXT,
          address TEXT,
          PRIMARY KEY (target_id, ts)
        ) WITHOUT ROWID;

        CREATE TABLE outages (
          id INTEGER PRIMARY KEY,
          kind TEXT NOT NULL,
          start_ts INTEGER NOT NULL,
          end_ts INTEGER,
          end_confirmed INTEGER NOT NULL DEFAULT 1,
          gateway_status TEXT NOT NULL,
          cycles_internet INTEGER NOT NULL DEFAULT 0,
          cycles_local INTEGER NOT NULL DEFAULT 0,
          cycles_no_network INTEGER NOT NULL DEFAULT 0,
          interval_sec INTEGER NOT NULL
        );
        CREATE INDEX ix_outages_start ON outages(start_ts);

        CREATE TABLE gaps (
          id INTEGER PRIMARY KEY,
          start_ts INTEGER NOT NULL,
          end_ts INTEGER NOT NULL,
          reason TEXT NOT NULL
        );
        CREATE INDEX ix_gaps_start ON gaps(start_ts);

        CREATE TABLE rollups (
          target_id INTEGER NOT NULL,
          slot_ts INTEGER NOT NULL,
          sent INTEGER NOT NULL,
          received INTEGER NOT NULL,
          rtt_sum REAL NOT NULL,
          rtt_min REAL,
          rtt_max REAL,
          jitter_sum REAL NOT NULL,
          jitter_pairs INTEGER NOT NULL,
          first_ok_ts INTEGER,
          first_ok_rtt REAL,
          last_ok_ts INTEGER,
          last_ok_rtt REAL,
          PRIMARY KEY (target_id, slot_ts)
        ) WITHOUT ROWID;

        CREATE TABLE meta (
          key TEXT PRIMARY KEY,
          value INTEGER NOT NULL
        );

        CREATE TABLE settings (
          key TEXT PRIMARY KEY,
          value TEXT NOT NULL
        );
        """;

    private const string SeedV1 = """
        INSERT INTO targets (id, kind, label, host, dns_query_name, builtin, sort_order) VALUES
          (1, 'gateway', 'Gateway',        NULL,      NULL,          1, 1),
          (2, 'icmp',    'Cloudflare',     '1.1.1.1', NULL,          1, 2),
          (3, 'icmp',    'Google',         '8.8.8.8', NULL,          1, 3),
          (4, 'icmp',    'Quad9',          '9.9.9.9', NULL,          1, 4),
          (5, 'dns',     'System DNS',     NULL,      'example.com', 1, 5),
          (6, 'dns',     'Cloudflare DNS', '1.1.1.1', 'example.com', 1, 6),
          (7, 'dns',     'Google DNS',     '8.8.8.8', 'example.com', 1, 7);
        """;
}
