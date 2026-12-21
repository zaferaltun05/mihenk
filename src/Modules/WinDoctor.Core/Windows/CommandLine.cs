namespace WinDoctor.Core.Windows;

public static class CommandLine
{
    /// <summary>
    /// Splits a registry command into program and arguments. Unquoted paths with spaces are resolved to the shortest
    /// prefix that is an existing file, the way Windows does it.
    /// </summary>
    public static (string File, string Arguments) Split(string command, Func<string, bool>? exists = null)
    {
        exists ??= System.IO.File.Exists;
        var text = Environment.ExpandEnvironmentVariables(command).Trim();
        if (text.StartsWith('"'))
        {
            var end = text.IndexOf('"', 1);
            return end < 0 ? (text[1..], "") : (text[1..end], text[(end + 1)..].Trim());
        }
        if (Path.IsPathRooted(text))
        {
            for (var i = text.IndexOf(' '); i > 0; i = text.IndexOf(' ', i + 1))
                if (exists(text[..i])) return (text[..i], text[(i + 1)..].Trim());
            if (exists(text)) return (text, "");
            var exe = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exe > 0) return (text[..(exe + 4)], text[(exe + 4)..].Trim());
        }
        var space = text.IndexOf(' ');
        return space < 0 ? (text, "") : (text[..space], text[(space + 1)..].Trim());
    }
}
