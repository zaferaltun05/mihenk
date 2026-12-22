using System.IO.Compression;

namespace LanRadar.Core;

/// <summary>Maker of a network card from the first half of its address. The IEEE list is inside the program, nothing is looked up online.</summary>
public static class Vendors
{
    private static readonly Lazy<Dictionary<string, string>> List = new(Load);

    public static string? Find(string mac) => List.Value.GetValueOrDefault(mac.Replace(":", "")[..6].ToUpperInvariant());

    private static Dictionary<string, string> Load()
    {
        using var file = typeof(Vendors).Assembly.GetManifestResourceStream("oui.txt.gz")!;
        using var reader = new StreamReader(new GZipStream(file, CompressionMode.Decompress));
        var list = new Dictionary<string, string>(41000);
        while (reader.ReadLine() is { } line) list[line[..6]] = line[7..];
        return list;
    }
}
