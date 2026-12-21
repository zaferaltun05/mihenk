using System.Text;
using System.Text.Json;
using BatteryScope.Core.Models;

namespace BatteryScope.Core.Storage;

public sealed class HistoryStore
{
    private readonly string _filePath;
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public HistoryStore(string filePath)
    {
        _filePath = filePath;
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
    }

    public void Append(BatterySnapshot snapshot)
    {
        string line = JsonSerializer.Serialize(snapshot, JsonOpts);
        File.AppendAllText(_filePath, line + Environment.NewLine, Encoding.UTF8);
    }

    public IReadOnlyList<BatterySnapshot> ReadRecent(int maxEntries = 200)
    {
        if (!File.Exists(_filePath)) return [];
        var list = new List<BatterySnapshot>();
        foreach (var line in File.ReadLines(_filePath, Encoding.UTF8))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                var item = JsonSerializer.Deserialize<BatterySnapshot>(line, JsonOpts);
                if (item is not null) list.Add(item);
            }
            catch { }
        }
        return list.Count > maxEntries ? list.Skip(list.Count - maxEntries).ToList() : list;
    }

    public void Clear()
    {
        if (File.Exists(_filePath)) File.Delete(_filePath);
    }
}
