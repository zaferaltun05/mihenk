using System.Text.RegularExpressions;

namespace WinDoctor.Core.Analysis;

/// <summary>One install result from the Windows Update log (event 19 success, 20 failure).</summary>
public sealed record UpdateEvent(DateTimeOffset When, bool Succeeded, string Title, string UpdateId, string? ErrorCode = null);

/// <param name="FromStore">An app from Microsoft Store rather than a Windows update.</param>
/// <param name="InUse">0x80073D02: the app was open, so its files could not be replaced.</param>
public sealed record UpdateFailure(string Title, string ErrorCode, DateTimeOffset When, bool FromStore, bool InUse);

public static partial class UpdateHistory
{
    /// <summary>Failures that no later install of the same update has settled; the newest one per update.</summary>
    public static IReadOnlyList<UpdateFailure> Unresolved(IEnumerable<UpdateEvent> events)
    {
        var all = events.ToList();
        return [.. all.Where(f => !f.Succeeded && !all.Any(s => s.Succeeded && s.When > f.When && Same(s, f)))
            .GroupBy(Key).Select(g => g.MaxBy(f => f.When)!).OrderByDescending(f => f.When)
            .Select(f =>
            {
                var store = StoreTitle().Match(f.Title);
                var code = (f.ErrorCode ?? "").Trim();
                return new UpdateFailure(store.Success ? store.Groups[1].Value : f.Title, code, f.When, store.Success, code.Equals("0x80073D02", StringComparison.OrdinalIgnoreCase));
            })];
    }

    private static bool Same(UpdateEvent a, UpdateEvent b) => a.UpdateId.Length > 0 && a.UpdateId == b.UpdateId || Key(a) == Key(b);

    /// <summary>The KB number when there is one (titles change with each definition version), else the title.</summary>
    private static string Key(UpdateEvent e) => Kb().Match(e.Title) is { Success: true } m ? m.Value.ToUpperInvariant() : e.Title;

    [GeneratedRegex(@"\bKB\d{6,8}\b", RegexOptions.IgnoreCase)] private static partial Regex Kb();
    [GeneratedRegex(@"^9[A-Z0-9]{11}-(.+)$")] private static partial Regex StoreTitle();
}
