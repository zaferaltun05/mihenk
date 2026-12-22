using System.Text;

namespace BackupCheck.Core;

public static class CsvReport
{
    /// <summary>One line per issue, with a semicolon as Excel expects it in many European settings.</summary>
    public static string Build(CompareResult result, Func<Issue, string> kind, Func<Issue, string> detail, params string[] header)
    {
        var text = new StringBuilder().AppendLine(string.Join(';', header.Select(Cell)));
        foreach (var issue in result.Issues) text.AppendLine(string.Join(';', new[] { kind(issue), issue.RelativePath, issue.Bytes.ToString(), detail(issue) }.Select(Cell)));
        return text.ToString();
    }

    /// <summary>A file name that starts like a formula must not run as one in a spreadsheet.</summary>
    private static string Cell(string value)
    {
        if (value.Length > 0 && value[0] is ('=' or '+' or '-' or '@' or '\t' or '\r')) value = "'" + value;
        return '"' + value.Replace("\"", "\"\"") + '"';
    }
}
