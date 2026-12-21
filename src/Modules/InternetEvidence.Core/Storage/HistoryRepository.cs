using InternetEvidence.Core.Models;

namespace InternetEvidence.Core.Storage;

public sealed class HistoryRepository(Database db)
{
    public HistoryUsage GetUsage()
    {
        using var c = db.Open();
        long Count(string sql) => Convert.ToInt64(Database.Scalar(c, sql));
        long? Nullable(string sql) => Database.Scalar(c, sql) is long v ? v : null;

        long size = 0;
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var f = new FileInfo(db.Path + suffix);
            if (f.Exists) size += f.Length;
        }
        return new HistoryUsage(
            size,
            Count("SELECT COUNT(*) FROM samples"),
            Count("SELECT COUNT(*) FROM outages"),
            Nullable("SELECT MIN(ts) FROM cycles"),
            Nullable("SELECT MAX(ts) FROM cycles"));
    }

    /// <summary>
    /// Deletes measurements before <paramref name="before"/> rounded down to 15 minutes (or everything when null). An ongoing
    /// outage is kept. Compacts the file afterwards when <paramref name="vacuum"/> is true.
    /// </summary>
    public DeleteResult Delete(long? before, bool vacuum = true)
    {
        // Align to rollup slots so no partially deleted slot keeps stale aggregates.
        if (before is { } b0) before = RollupRepository.FloorSlot(b0);
        var limit = before ?? long.MaxValue;
        long samples, outages;
        using (var c = db.Open())
        {
            using var tx = c.BeginTransaction();
            samples = Exec(c, tx, "DELETE FROM samples WHERE ts < $b", limit);
            Exec(c, tx, "DELETE FROM cycles WHERE ts < $b", limit);
            Exec(c, tx, "DELETE FROM gaps WHERE end_ts <= $b OR $b = 9223372036854775807", limit);
            RollupRepository.Delete(c, tx, before);
            outages = Exec(c, tx, "DELETE FROM outages WHERE end_ts IS NOT NULL AND (end_ts <= $b OR $b = 9223372036854775807)", limit);
            tx.Commit();
        }
        if (vacuum)
        {
            using var c = db.Open();
            Database.Exec(c, "PRAGMA wal_checkpoint(TRUNCATE); VACUUM;");
        }
        return new DeleteResult(samples, outages);
    }

    private static long Exec(Microsoft.Data.Sqlite.SqliteConnection c, Microsoft.Data.Sqlite.SqliteTransaction tx, string sql, long before)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$b", before);
        return cmd.ExecuteNonQuery();
    }
}
