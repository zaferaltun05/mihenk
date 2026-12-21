using System.Globalization;
using System.Text;
using InternetEvidence.Core.Errors;
using InternetEvidence.Core.Models;
using InternetEvidence.Core.Storage;

namespace InternetEvidence.Core.Reports;

public enum CsvDataset { Samples, Outages, Summary }

/// <summary>
/// RFC 4180 CSV (comma, CRLF, UTF-8 with BOM so Excel detects the encoding). Numbers use the
/// invariant culture. Timestamps are written in UTC (ISO 8601) and in local time.
/// Text that a spreadsheet could interpret as a formula is prefixed with an apostrophe.
/// </summary>
public sealed class CsvExporter(
    MeasurementRepository measurements,
    EventRepository events,
    SummaryBuilder summaries,
    Func<IReadOnlyDictionary<long, Target>> targets,
    TimeZoneInfo? timeZone = null)
{
    public static readonly Encoding Utf8Bom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
    private readonly TimeZoneInfo _tz = timeZone ?? TimeZoneInfo.Local;

    public static CsvDataset ParseDataset(string? value) => value switch
    {
        "samples" => CsvDataset.Samples,
        "outages" => CsvDataset.Outages,
        "summary" => CsvDataset.Summary,
        _ => throw AppException.Invalid("dataset", "dataset must be samples, outages or summary"),
    };

    public void Write(Stream output, CsvDataset dataset, long from, long to, long now)
    {
        MeasurementRepository.ValidateRange(from, to);
        using var w = new StreamWriter(output, Utf8Bom, 64 * 1024, leaveOpen: true) { NewLine = "\r\n" };
        switch (dataset)
        {
            case CsvDataset.Samples: WriteSamples(w, from, to); break;
            case CsvDataset.Outages: WriteOutages(w, from, to, now); break;
            case CsvDataset.Summary: WriteSummary(w, from, to, now); break;
        }
    }

    private void WriteSamples(StreamWriter w, long from, long to)
    {
        var map = targets();
        Row(w, "timestamp_utc", "timestamp_local", "target_id", "target_label", "target_kind", "address", "ok", "rtt_ms", "error");
        measurements.ExportSamples(from, to, s =>
        {
            map.TryGetValue(s.TargetId, out var t);
            Row(w, Utc(s.Ts), Local(s.Ts), s.TargetId.ToString(CultureInfo.InvariantCulture), t?.Label ?? "",
                t is null ? "" : Code(t.Kind), s.Address ?? "", s.Ok ? "1" : "0", Num(s.RttMs), s.Error ?? "");
        });
    }

    private void WriteOutages(StreamWriter w, long from, long to, long now)
    {
        Row(w, "id", "kind", "start_utc", "end_utc", "start_local", "end_local", "duration_s", "ongoing", "end_confirmed",
            "gateway_status", "cycles_internet_down", "cycles_local_down", "cycles_no_network", "interval_s");
        foreach (var o in events.ListOutages(from, to, now).Items.OrderBy(o => o.StartTs))
        {
            Row(w, Int(o.Id), Code(o.Kind), Utc(o.StartTs), o.EndTs is { } e ? Utc(e) : "", Local(o.StartTs),
                o.EndTs is { } e2 ? Local(e2) : "", Num(o.DurationMs / 1000.0), o.Ongoing ? "1" : "0", o.EndConfirmed ? "1" : "0",
                o.GatewayStatus, Int(o.Cycles.InternetDown), Int(o.Cycles.LocalDown), Int(o.Cycles.NoNetwork), Int(o.IntervalSec));
        }
    }

    private void WriteSummary(StreamWriter w, long from, long to, long now)
    {
        var map = targets();
        var s = summaries.Build(from, to, now, map.Keys.Order());
        Row(w, "range_start_utc", "range_end_utc", "measured_s", "gap_s", "uptime_pct", "outage_count", "outage_total_s",
            "target_id", "target_label", "target_kind", "sent", "received", "loss_pct", "rtt_min_ms", "rtt_avg_ms", "rtt_max_ms",
            "rtt_p95_ms", "jitter_ms");
        foreach (var t in s.Targets.Where(t => t.Sent > 0))
        {
            map.TryGetValue(t.TargetId, out var target);
            Row(w, Utc(from), Utc(to), Num(s.MeasuredMs / 1000.0), Num(s.GapMs / 1000.0), Num(s.UptimePct), Int(s.OutageCount),
                Num(s.OutageTotalMs / 1000.0), Int(t.TargetId), target?.Label ?? "", target is null ? "" : Code(target.Kind),
                Int(t.Sent), Int(t.Received), Num(t.LossPct), Num(t.RttMinMs), Num(t.RttAvgMs), Num(t.RttMaxMs), Num(t.RttP95Ms), Num(t.JitterMs));
        }
    }

    private static string Code<T>(T v) where T : struct, Enum => Storage.Codes.ToCode(v);
    private static string Int(long v) => v.ToString(CultureInfo.InvariantCulture);
    private static string Num(double? v) => v?.ToString("0.###", CultureInfo.InvariantCulture) ?? "";
    private static string Utc(long ts) => DateTimeOffset.FromUnixTimeMilliseconds(ts).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
    private string Local(long ts) => TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(ts), _tz).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static void Row(StreamWriter w, params string[] fields)
    {
        for (var i = 0; i < fields.Length; i++)
        {
            if (i > 0) w.Write(',');
            w.Write(Escape(fields[i]));
        }
        w.WriteLine();
    }

    internal static string Escape(string field)
    {
        if (field.Length > 0 && "=+-@\t\r".Contains(field[0]) && !double.TryParse(field, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            field = "'" + field;
        return field.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + field.Replace("\"", "\"\"") + "\"" : field;
    }
}
