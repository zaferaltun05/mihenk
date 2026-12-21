using System.Globalization;
using System.Text.RegularExpressions;
using BatteryScope.Core.Models;

namespace BatteryScope.Core.Analysis;

public sealed record PowerCfgParsedReport(
    string? Name,
    string? Manufacturer,
    string? Chemistry,
    int? DesignCapacityMwh,
    int? FullChargeCapacityMwh,
    int? CycleCount,
    IReadOnlyList<CapacityHistoryPoint> History);

public static partial class PowerCfgReportParser
{
    [GeneratedRegex(@"<tr[^>]*>.*?<td[^>]*>\s*([^<]+?)\s*</td>.*?<td[^>]*>\s*([^<]+?)\s*</td>.*?</tr>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex TwoColRowRegex();

    [GeneratedRegex(@"<tr[^>]*>\s*<td[^>]*>\s*([^<]+?)\s*</td>\s*<td[^>]*>\s*([\d,\.\s]+)\s*mWh\s*</td>\s*<td[^>]*>\s*([\d,\.\s]+)\s*mWh\s*</td>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex HistoryRowRegex();

    public static PowerCfgParsedReport ParseHtml(string html)
    {
        string? name = null, manufacturer = null, chemistry = null;
        int? design = null, full = null, cycles = null;

        foreach (Match m in TwoColRowRegex().Matches(html))
        {
            string k = m.Groups[1].Value.Trim().ToUpperInvariant();
            string v = System.Net.WebUtility.HtmlDecode(m.Groups[2].Value).Trim();
            if (string.IsNullOrEmpty(v) || v == "-") continue;

            if (k == "NAME" && name is null) name = v;
            else if (k == "MANUFACTURER" && manufacturer is null) manufacturer = v;
            else if (k == "CHEMISTRY" && chemistry is null) chemistry = v;
            else if (k == "DESIGN CAPACITY" && design is null) design = ParseMwh(v);
            else if (k == "FULL CHARGE CAPACITY" && full is null) full = ParseMwh(v);
            else if (k == "CYCLE COUNT" && cycles is null && int.TryParse(v.Replace(",", "").Replace(".", ""), out int c)) cycles = c;
        }

        var history = new List<CapacityHistoryPoint>();
        foreach (Match m in HistoryRowRegex().Matches(html))
        {
            string period = Regex.Replace(m.Groups[1].Value, @"\s+", " ").Trim();
            int? f = ParseMwh(m.Groups[2].Value);
            int? d = ParseMwh(m.Groups[3].Value);
            if (f is > 0 && d is > 0)
            {
                history.Add(new CapacityHistoryPoint(period, f.Value, d.Value));
            }
        }

        return new PowerCfgParsedReport(name, manufacturer, chemistry, design, full, cycles, history);
    }

    private static int? ParseMwh(string raw)
    {
        var digits = new string(raw.Where(char.IsDigit).ToArray());
        return int.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out int val) && val > 0 ? val : null;
    }
}
