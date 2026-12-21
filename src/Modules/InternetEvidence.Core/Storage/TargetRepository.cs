using System.Net;
using InternetEvidence.Core.Errors;
using InternetEvidence.Core.Models;
using InternetEvidence.Core.Probes;
using Microsoft.Data.Sqlite;

namespace InternetEvidence.Core.Storage;

public sealed class TargetRepository(Database db)
{
    public const int LabelMax = 40;
    public const int MaxTargets = 32;

    public IReadOnlyList<Target> List(bool includeDisabled = true)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, kind, label, host, dns_query_name, enabled, builtin FROM targets WHERE deleted = 0"
                          + (includeDisabled ? "" : " AND enabled = 1") + " ORDER BY sort_order, id";
        using var r = cmd.ExecuteReader();
        var list = new List<Target>();
        while (r.Read()) list.Add(Read(r));
        return list;
    }

    /// <summary>Includes soft-deleted targets (needed to label historical data).</summary>
    public IReadOnlyDictionary<long, Target> AllById()
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, kind, label, host, dns_query_name, enabled, builtin FROM targets";
        using var r = cmd.ExecuteReader();
        var map = new Dictionary<long, Target>();
        while (r.Read())
        {
            var t = Read(r);
            map[t.Id] = t;
        }
        return map;
    }

    public Target Get(long id) =>
        List().FirstOrDefault(t => t.Id == id) ?? throw AppException.NotFound($"Target {id} not found", "id");

    public Target Add(TargetInput input)
    {
        Validate(input);
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        var count = Convert.ToInt32(Scalar(c, tx, "SELECT COUNT(*) FROM targets WHERE deleted = 0"));
        if (count >= MaxTargets) throw AppException.NotAllowed($"At most {MaxTargets} targets are supported");

        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO targets (kind, label, host, dns_query_name, enabled, builtin, sort_order)
            VALUES ($kind, $label, $host, $q, 1, 0, (SELECT COALESCE(MAX(sort_order), 0) + 1 FROM targets))
            RETURNING id
            """;
        cmd.Parameters.AddWithValue("$kind", Codes.ToCode(input.Kind));
        cmd.Parameters.AddWithValue("$label", input.Label.Trim());
        cmd.Parameters.AddWithValue("$host", input.Host.Trim());
        cmd.Parameters.AddWithValue("$q", input.Kind == TargetKind.Dns
            ? (string.IsNullOrWhiteSpace(input.DnsQueryName) ? ProbeRunner.DefaultDnsQueryName : input.DnsQueryName.Trim())
            : DBNull.Value);
        var id = Convert.ToInt64(cmd.ExecuteScalar());
        tx.Commit();
        return Get(id);
    }

    public Target Update(long id, TargetPatch patch)
    {
        var t = Get(id);
        if (t.Builtin && (patch.Host is not null || patch.DnsQueryName is not null))
            throw AppException.NotAllowed("Built-in targets: only label and enabled can change", patch.Host is not null ? "host" : "dnsQueryName");

        var next = t with
        {
            Label = patch.Label?.Trim() ?? t.Label,
            Enabled = patch.Enabled ?? t.Enabled,
            Host = patch.Host?.Trim() ?? t.Host,
            DnsQueryName = patch.DnsQueryName?.Trim() ?? t.DnsQueryName,
        };
        ValidateLabel(next.Label);
        if (!t.Builtin)
            Validate(new TargetInput { Kind = next.Kind, Label = next.Label, Host = next.Host ?? "", DnsQueryName = next.DnsQueryName });

        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE targets SET label = $label, enabled = $enabled, host = $host, dns_query_name = $q WHERE id = $id";
        cmd.Parameters.AddWithValue("$label", next.Label);
        cmd.Parameters.AddWithValue("$enabled", next.Enabled ? 1 : 0);
        cmd.Parameters.AddWithValue("$host", (object?)next.Host ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$q", (object?)next.DnsQueryName ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
        return Get(id);
    }

    /// <summary>Soft delete: history of the target stays readable.</summary>
    public void Remove(long id)
    {
        var t = Get(id);
        if (t.Builtin) throw AppException.NotAllowed("Built-in targets cannot be removed", "id");
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE targets SET deleted = 1, enabled = 0 WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public static void Validate(TargetInput input)
    {
        if (input.Kind is not (TargetKind.Icmp or TargetKind.Dns))
            throw AppException.Invalid("kind", "kind must be icmp or dns");
        ValidateLabel(input.Label);
        if (!AddressClassifier.IsValidHost(input.Host))
            throw AppException.Invalid("host", "host must be an IP address or a hostname");
        if (input.Kind == TargetKind.Dns && !string.IsNullOrWhiteSpace(input.DnsQueryName)
            && !AddressClassifier.IsValidHostname(input.DnsQueryName))
            throw AppException.Invalid("dnsQueryName", "dnsQueryName must be a hostname");
    }

    private static void ValidateLabel(string? label)
    {
        var l = label?.Trim() ?? "";
        if (l.Length is 0 or > LabelMax) throw AppException.Invalid("label", $"label must be 1..{LabelMax} characters");
    }

    /// <summary>Role known without probing: literal IPs are classified; automatic targets are local.</summary>
    public static TargetRole StaticRole(TargetKind kind, string? host) =>
        kind == TargetKind.Gateway || host is null ? TargetRole.Local
        : IPAddress.TryParse(host, out var ip) ? AddressClassifier.RoleOf(ip)
        : TargetRole.Internet;

    private static Target Read(SqliteDataReader r)
    {
        var kind = Codes.Parse<TargetKind>(r.GetString(1));
        var host = r.IsDBNull(3) ? null : r.GetString(3);
        return new Target
        {
            Id = r.GetInt64(0),
            Kind = kind,
            Label = r.GetString(2),
            Host = host,
            DnsQueryName = r.IsDBNull(4) ? null : r.GetString(4),
            Enabled = r.GetInt64(5) != 0,
            Builtin = r.GetInt64(6) != 0,
            Role = StaticRole(kind, host),
            ResolvedAddress = host is not null && IPAddress.TryParse(host, out _) ? host : null,
        };
    }

    private static object? Scalar(SqliteConnection c, SqliteTransaction tx, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }
}
