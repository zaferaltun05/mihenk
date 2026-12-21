using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WinDoctor.Core.Repair;

public enum RepairOutcome { Completed, RestartNeeded, Skipped, Refused, Failed, Lost }

/// <param name="Text">What Windows itself wrote, without the progress lines.</param>
public sealed record RepairResult(string Id, RepairOutcome Outcome, int? ExitCode, string Text);

/// <summary>Reads the text of a repair as it arrives: percentages, the remaining lines and the closing marker.</summary>
public sealed partial class RepairOutput
{
    private readonly StringBuilder _line = new();
    private readonly List<string> _lines = [];

    public double? Percent { get; private set; }
    public string? End { get; private set; }

    /// <summary>Returns true when the percentage moved.</summary>
    public bool Add(ReadOnlySpan<char> text)
    {
        var before = Percent;
        foreach (var c in text)
        {
            if (c is '\r' or '\n' or '\b') Flush();
            else if (c is not ('\0' or '\uFEFF')) _line.Append(c);
        }
        ReadPercent(_line.ToString());
        return Percent != before;
    }

    public RepairResult Result(string id)
    {
        Flush();
        var text = string.Join('\n', _lines.TakeLast(12));
        var parts = End?.Split(' ');
        int? code = parts is { Length: 2 } && int.TryParse(parts[1], out var n) ? n : null;
        var outcome = parts?[0] switch
        {
            "skipped" => RepairOutcome.Skipped,
            "exit" when code is 0 => RepairOutcome.Completed,
            "exit" when code is 3010 => RepairOutcome.RestartNeeded, // ERROR_SUCCESS_REBOOT_REQUIRED
            null => RepairOutcome.Lost,
            _ => RepairOutcome.Failed,
        };
        return new(id, outcome, parts?[0] == "exit" ? code : null, text);
    }

    private void Flush()
    {
        var line = _line.ToString().Trim();
        _line.Clear();
        if (line.Length == 0) return;
        if (line.StartsWith("@@", StringComparison.Ordinal)) { End = line[2..]; return; }
        if (!ReadPercent(line) && _lines.LastOrDefault() != line) _lines.Add(line);
    }

    /// <summary>"[=== 12.3% ]", "Verification 45% complete." and "%45 tamamlandı".</summary>
    private bool ReadPercent(string line)
    {
        var m = Number().Match(line);
        if (!m.Success || !double.TryParse((m.Groups[1].Value + m.Groups[2].Value).Replace(',', '.'), CultureInfo.InvariantCulture, out var v) || v > 100) return false;
        Percent = v;
        return true;
    }

    [GeneratedRegex(@"(\d{1,3}(?:[.,]\d+)?)\s?%|%\s?(\d{1,3}(?:[.,]\d+)?)(?!\d)")] private static partial Regex Number();
}
