using System.Text.Json;
using InternetEvidence.Core.Errors;
using InternetEvidence.Core.Json;
using InternetEvidence.Core.Models;

namespace InternetEvidence.Core.Settings;

public sealed record AppSettings
{
    public int IntervalSec { get; init; } = 5;
    public int TimeoutMs { get; init; } = 1000;
    public int OutageConfirmCycles { get; init; } = 2;
    public int RetentionDays { get; init; } = 365;
    public Language Language { get; init; } = Language.System;
    public Theme Theme { get; init; } = Theme.System;
    public bool StartWithWindows { get; init; }
    public bool StartMinimized { get; init; } = true;
    public bool CloseToTray { get; init; } = true;
    public bool NotifyOutages { get; init; } = true;

    public static readonly AppSettings Default = new();

    public const int IntervalMin = 1, IntervalMax = 300;
    public const int TimeoutMin = 200, TimeoutMax = 5000;
    public const int ConfirmMin = 1, ConfirmMax = 10;
    public const int RetentionMin = 7, RetentionMax = 3650;

    /// <summary>Throws <see cref="AppException"/> (invalid_params + field) when a value is out of range.</summary>
    public void Validate()
    {
        if (IntervalSec is < IntervalMin or > IntervalMax)
            throw AppException.Invalid("intervalSec", $"intervalSec must be {IntervalMin}..{IntervalMax}");
        if (TimeoutMs is < TimeoutMin or > TimeoutMax)
            throw AppException.Invalid("timeoutMs", $"timeoutMs must be {TimeoutMin}..{TimeoutMax}");
        if (TimeoutMs >= IntervalSec * 1000)
            throw AppException.Invalid("timeoutMs", "timeoutMs must be less than the measurement interval");
        if (OutageConfirmCycles is < ConfirmMin or > ConfirmMax)
            throw AppException.Invalid("outageConfirmCycles", $"outageConfirmCycles must be {ConfirmMin}..{ConfirmMax}");
        if (RetentionDays != 0 && RetentionDays is < RetentionMin or > RetentionMax)
            throw AppException.Invalid("retentionDays", $"retentionDays must be 0 or {RetentionMin}..{RetentionMax}");
        if (!Enum.IsDefined(Language)) throw AppException.Invalid("language", "Invalid language");
        if (!Enum.IsDefined(Theme)) throw AppException.Invalid("theme", "Invalid theme");
    }

    /// <summary>
    /// Applies a JSON patch object (subset of settings properties) and validates the result.
    /// Unknown properties and wrong types are rejected.
    /// </summary>
    public AppSettings ApplyPatch(JsonElement patch)
    {
        if (patch.ValueKind != JsonValueKind.Object)
            throw AppException.Invalid("patch", "patch must be an object");

        var current = JsonSerializer.SerializeToNode(this, JsonDefaults.Options)!.AsObject();
        foreach (var prop in patch.EnumerateObject())
        {
            if (!current.ContainsKey(prop.Name))
                throw AppException.Invalid(prop.Name, $"Unknown setting '{prop.Name}'");
            current[prop.Name] = System.Text.Json.Nodes.JsonNode.Parse(prop.Value.GetRawText());
        }

        AppSettings next;
        try
        {
            next = current.Deserialize<AppSettings>(JsonDefaults.Options)
                   ?? throw AppException.Invalid("patch", "Invalid settings");
        }
        catch (JsonException ex)
        {
            var field = ex.Path?.TrimStart('$', '.') is { Length: > 0 } p ? p : "patch";
            throw AppException.Invalid(field, $"Invalid value for '{field}'");
        }
        next.Validate();
        return next;
    }
}
