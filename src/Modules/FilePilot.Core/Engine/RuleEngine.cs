using System.Globalization;
using System.Text.RegularExpressions;
using FilePilot.Core.Exif;
using FilePilot.Core.Models;

namespace FilePilot.Core.Engine;

public static class RuleEngine
{
    private static readonly char[] InvalidFileChars = Path.GetInvalidFileNameChars();

    public static DryRunPlan BuildPlan(string rootFolder, IReadOnlyList<FileRule> rules, bool includeSubfolders = false)
    {
        rootFolder = Path.GetFullPath(rootFolder); // one spelling for every path below
        if (!Directory.Exists(rootFolder))
            throw new DirectoryNotFoundException($"Folder not found: {rootFolder}");

        var option = includeSubfolders ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        var files = Directory.GetFiles(rootFolder, "*", option)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var activeRules = rules.Where(r => r.Enabled).ToList();
        var proposed = new List<(string Src, string Dst, string Rel)>(files.Count);

        for (int idx = 0; idx < files.Count; idx++)
        {
            string src = files[idx];
            string dir = Path.GetDirectoryName(src) ?? rootFolder;
            string name = Path.GetFileNameWithoutExtension(src);
            string ext = Path.GetExtension(src);
            string subFolder = "";
            DateTime? cachedDate = null;

            DateTime GetFileDate()
            {
                if (cachedDate.HasValue) return cachedDate.Value;
                cachedDate = ExifDateReader.TryReadDateTaken(src) ?? File.GetLastWriteTime(src);
                return cachedDate.Value;
            }

            foreach (var rule in activeRules)
            {
                switch (rule.Type)
                {
                    case RuleType.FindReplace when !string.IsNullOrEmpty(rule.Param1):
                        name = name.Replace(rule.Param1, rule.Param2 ?? "", StringComparison.OrdinalIgnoreCase);
                        break;
                    case RuleType.RegexReplace when !string.IsNullOrEmpty(rule.Param1):
                        try { name = Regex.Replace(name, rule.Param1, rule.Param2 ?? "", RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(200)); }
                        catch { }
                        break;
                    case RuleType.AddPrefix:
                        name = (rule.Param1 ?? "") + name;
                        break;
                    case RuleType.AddSuffix:
                        name = name + (rule.Param1 ?? "");
                        break;
                    case RuleType.ChangeCase:
                        name = (rule.Param1 ?? "lower").ToLowerInvariant() switch
                        {
                            "upper" => name.Replace('ı', 'I').ToUpperInvariant(),
                            "title" => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name.ToLowerInvariant()),
                            "slug" => Regex.Replace(PlainLetters(name), @"[^a-z0-9]+", "-").Trim('-'),
                            _ => name.Replace('İ', 'i').ToLowerInvariant()
                        };
                        break;
                    case RuleType.SequentialNumber:
                        int start = int.TryParse(rule.Param1, out int st) ? st : 1;
                        int pad = int.TryParse(rule.Param2, out int pd) ? Math.Clamp(pd, 1, 6) : 3;
                        name = $"{(start + idx).ToString($"D{pad}")}_{name}";
                        break;
                    case RuleType.AddDatePrefix:
                        string fmt = string.IsNullOrWhiteSpace(rule.Param1) ? "yyyy-MM-dd" : rule.Param1;
                        name = $"{GetFileDate().ToString(fmt, CultureInfo.InvariantCulture)}_{name}";
                        break;
                    case RuleType.ChangeExtension when !string.IsNullOrWhiteSpace(rule.Param1):
                        string cleanExt = rule.Param1.Trim();
                        ext = cleanExt.StartsWith('.') ? cleanExt : "." + cleanExt;
                        break;
                    case RuleType.OrganizeByCategory:
                        subFolder = Path.Combine(subFolder, ClassifyExtension(ext, rule.Param1 == "tr"));
                        break;
                    case RuleType.OrganizeByDate:
                        var dt = GetFileDate();
                        subFolder = Path.Combine(subFolder, dt.ToString("yyyy", CultureInfo.InvariantCulture), dt.ToString("MM", CultureInfo.InvariantCulture));
                        break;
                }
            }

            string targetDir = string.IsNullOrEmpty(subFolder) ? dir : Path.Combine(rootFolder, subFolder);
            string dst = Path.Combine(targetDir, name + ext);
            string rel = Path.GetRelativePath(rootFolder, dst);
            proposed.Add((src, dst, rel));
        }

        // Collision detection (case-insensitive for Windows)
        var dstCounts = proposed
            .GroupBy(p => p.Dst, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        var srcSet = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);

        var items = new List<PlannedOperation>(proposed.Count);
        foreach (var (src, dst, rel) in proposed)
        {
            string fileName = Path.GetFileName(dst);
            PlanItemStatus status;
            string? reason = null;

            if (string.IsNullOrWhiteSpace(Path.GetFileNameWithoutExtension(dst)) || fileName.IndexOfAny(InvalidFileChars) >= 0)
            {
                status = PlanItemStatus.InvalidName;
                reason = "Resulting filename is empty or contains invalid characters.";
            }
            else if (string.Equals(src, dst, StringComparison.Ordinal))
            {
                status = PlanItemStatus.Unchanged;
            }
            else if (dstCounts[dst] > 1)
            {
                status = PlanItemStatus.Conflict;
                reason = "Duplicate target path in batch.";
            }
            else if (File.Exists(dst) && !srcSet.Contains(dst))
            {
                status = PlanItemStatus.Conflict;
                reason = "Target file already exists on disk.";
            }
            else
            {
                status = PlanItemStatus.Ready;
            }

            items.Add(new PlannedOperation
            {
                SourcePath = src,
                DestinationPath = dst,
                SourceName = Path.GetRelativePath(rootFolder, src),
                DestinationRelative = rel,
                Status = status,
                Reason = reason
            });
        }

        return new DryRunPlan { RootFolder = rootFolder, Items = items };
    }

    /// <summary>Folder for a file type; Turkish folder names on request.</summary>
    public static string ClassifyExtension(string ext, bool turkish) => ClassifyExtension(ext) is var name && !turkish ? name : name switch
    {
        "Images" => "Görseller",
        "Documents" => "Belgeler",
        "Audio" => "Ses",
        "Video" => "Videolar",
        "Archives" => "Arşivler",
        "Code" => "Kod",
        _ => "Diğer"
    };

    public static string ClassifyExtension(string ext) => ext.ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".bmp" or ".tif" or ".tiff" or ".svg" or ".heic" => "Images",
        ".pdf" or ".doc" or ".docx" or ".xls" or ".xlsx" or ".ppt" or ".pptx" or ".txt" or ".md" or ".csv" => "Documents",
        ".mp3" or ".wav" or ".flac" or ".aac" or ".ogg" or ".m4a" => "Audio",
        ".mp4" or ".mkv" or ".avi" or ".mov" or ".webm" => "Video",
        ".zip" or ".7z" or ".rar" or ".tar" or ".gz" => "Archives",
        ".cs" or ".js" or ".ts" or ".py" or ".json" or ".xml" or ".html" or ".css" or ".sql" => "Code",
        _ => "Other"
    };

    /// <summary>"Çalışma" becomes "calisma": letters keep their base form instead of turning into dashes.</summary>
    private static string PlainLetters(string name) =>
        string.Concat(name.Replace('ı', 'i').Normalize(System.Text.NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)).ToLowerInvariant();
}
