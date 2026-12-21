using System.Text.Json;
using InternetEvidence.Core.Json;
using InternetEvidence.Core.Settings;

namespace InternetEvidence.Core.Storage;

public sealed class SettingsRepository(Database db)
{
    private const string Key = "app";

    /// <summary>Stored settings, or defaults when missing or unreadable (invalid stored values fall back too).</summary>
    public AppSettings Load()
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT value FROM settings WHERE key = $k";
        cmd.Parameters.AddWithValue("$k", Key);
        if (cmd.ExecuteScalar() is not string json) return AppSettings.Default;
        try
        {
            var s = JsonSerializer.Deserialize<AppSettings>(json, JsonDefaults.Options) ?? AppSettings.Default;
            s.Validate();
            return s;
        }
        catch (Exception ex) when (ex is JsonException or Errors.AppException)
        {
            return AppSettings.Default;
        }
    }

    public void Save(AppSettings settings)
    {
        settings.Validate();
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO settings (key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value";
        cmd.Parameters.AddWithValue("$k", Key);
        cmd.Parameters.AddWithValue("$v", JsonSerializer.Serialize(settings, JsonDefaults.Options));
        cmd.ExecuteNonQuery();
    }
}
