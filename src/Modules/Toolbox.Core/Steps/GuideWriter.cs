using System.Net;
using System.Text;

namespace Toolbox.Core.Steps;

public sealed record GuideStep(string Text, byte[] Picture);

public static class GuideWriter
{
    /// <summary>One file with the pictures inside, so it can be mailed or put on a wiki as it is.</summary>
    public static string Html(string title, string language, IReadOnlyList<GuideStep> steps)
    {
        var html = new StringBuilder($$"""
            <!doctype html>
            <html lang="{{language}}">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{{WebUtility.HtmlEncode(title)}}</title>
            <style>
            body{font:16px/1.5 "Segoe UI",system-ui,sans-serif;color:#1a1a1e;max-width:860px;margin:0 auto;padding:40px 28px}
            h1{font-size:26px;line-height:1.25;margin:0 0 28px}
            section{margin:0 0 34px;break-inside:avoid}
            p{margin:0 0 10px;font-weight:600}
            img{display:block;max-width:100%;max-height:760px;border:1px solid #cbcbd2}
            @media print{body{padding:14mm 14mm}img{max-height:200mm} }
            </style>
            </head>
            <body>
            <h1>{{WebUtility.HtmlEncode(title)}}</h1>

            """);
        for (var i = 0; i < steps.Count; i++)
            html.Append($"<section><p>{i + 1}. {WebUtility.HtmlEncode(steps[i].Text)}</p><img alt=\"\" src=\"data:image/png;base64,{Convert.ToBase64String(steps[i].Picture)}\"></section>\n");
        return html.Append("</body>\n</html>\n").ToString();
    }

    /// <summary>Writes the text file and a folder of pictures with the same name beside it.</summary>
    public static void Markdown(string path, string title, IReadOnlyList<GuideStep> steps)
    {
        var folder = Path.GetFileNameWithoutExtension(path) + "-images";
        Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(path)!, folder));
        static string Escape(string s) => string.Concat(s.ReplaceLineEndings(" ").Select(c => "\\`*_[]<>#".Contains(c) ? "\\" + c : c.ToString()));
        var text = new StringBuilder($"# {Escape(title)}\n");
        for (var i = 0; i < steps.Count; i++)
        {
            File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(path)!, folder, $"{i + 1:00}.png"), steps[i].Picture);
            text.Append($"\n{i + 1}. {Escape(steps[i].Text)}\n\n   ![](<{folder}/{i + 1:00}.png>)\n");
        }
        File.WriteAllText(path, text.ToString());
    }
}
