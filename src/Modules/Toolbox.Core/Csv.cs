using System.Text;

namespace Toolbox.Core;

public static class Csv
{
    /// <summary>Quotes a field, and marks text that a spreadsheet would run as a formula.</summary>
    public static string Field(string value)
    {
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' && !double.TryParse(value, out _)) value = "'" + value;
        return value.AsSpan().ContainsAny(";,\"\r\n") ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    }

    public static string Line(params string[] fields) => string.Join(';', fields.Select(Field)) + "\r\n";

    /// <summary>The separator is whichever of ; and , the first line uses more.</summary>
    public static List<List<string>> Rows(string text)
    {
        var first = text.Split('\n', 2)[0];
        var separator = first.Count(c => c == ';') >= first.Count(c => c == ',') ? ';' : ',';
        var rows = new List<List<string>> { new() };
        var field = new StringBuilder();
        var quoted = false;
        void End() { var f = field.ToString(); field.Clear(); rows[^1].Add(f.Length > 1 && f[0] == '\'' && f[1] is '=' or '+' or '-' or '@' ? f[1..] : f); }
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted) { if (c != '"') field.Append(c); else if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; } else quoted = false; }
            else if (c == '"') quoted = true;
            else if (c == separator) End();
            else if (c == '\n') { End(); rows.Add([]); }
            else if (c != '\r') field.Append(c);
        }
        End();
        return [.. rows.Where(r => r.Count > 1 || r[0].Length > 0)];
    }
}
