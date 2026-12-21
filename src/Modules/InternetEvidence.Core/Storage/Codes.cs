using System.Text.Json;
using InternetEvidence.Core.Json;

namespace InternetEvidence.Core.Storage;

/// <summary>Enum ⇄ snake_case text, identical to the JSON representation.</summary>
public static class Codes
{
    public static string ToCode<T>(T value) where T : struct, Enum =>
        JsonSerializer.Serialize(value, JsonDefaults.Options).Trim('"');

    public static T Parse<T>(string code) where T : struct, Enum =>
        JsonSerializer.Deserialize<T>($"\"{code}\"", JsonDefaults.Options);
}
