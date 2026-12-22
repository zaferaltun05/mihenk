using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Win32;

namespace Toolbox.Core.Snapshots;

/// <param name="Scope">What was recorded: "policies", "services", "user", "machine" or "gpresult".</param>
/// <param name="Values">Path and text of every setting.</param>
public sealed record Snapshot(string Id, string Name, string Machine, DateTime Taken, string Scope, int Unreadable, bool Complete, SortedDictionary<string, string> Values);

public sealed record SnapshotHead(string Id, string Name, string Machine, DateTime Taken, string Scope, int Count, bool Complete);

public enum ChangeKind { Added, Removed, Changed }

public sealed record Change(ChangeKind Kind, string Path, string? Before, string? After);

/// <summary>Records registry settings so that two moments, or two computers, can be compared. Only reads.</summary>
public static class Recorder
{
    public const int MaxValues = 1_500_000;

    private static readonly Dictionary<string, (RegistryHive Hive, string Path)[]> Scopes = new()
    {
        ["policies"] = [(RegistryHive.LocalMachine, @"SOFTWARE\Policies"), (RegistryHive.CurrentUser, @"Software\Policies"), (RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies"), (RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Policies"), (RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\PolicyManager\current")],
        ["services"] = [(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services")],
        ["user"] = [(RegistryHive.CurrentUser, "Software"), (RegistryHive.CurrentUser, "Control Panel"), (RegistryHive.CurrentUser, "Environment")],
        ["machine"] = [(RegistryHive.LocalMachine, "SOFTWARE"), (RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control")],
    };

    public static Snapshot Take(string scope, string name, Action<int> progress, CancellationToken cancel)
    {
        if (!Scopes.TryGetValue(scope, out var roots)) throw new ArgumentException(scope);
        var values = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var unreadable = 0;
        foreach (var (hive, path) in roots)
        {
            using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var key = root.OpenSubKey(path);
            if (key is not null) Walk(key, (hive == RegistryHive.LocalMachine ? "HKLM\\" : "HKCU\\") + path);
        }
        return new(Guid.NewGuid().ToString("N"), name, Environment.MachineName, DateTime.Now, scope, unreadable, values.Count < MaxValues, values);

        void Walk(RegistryKey key, string path)
        {
            cancel.ThrowIfCancellationRequested();
            if (values.Count >= MaxValues) return;
            string[] names, children;
            try { names = key.GetValueNames(); children = key.GetSubKeyNames(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { unreadable++; return; }
            foreach (var n in names)
                try { values[$"{path}\\{(n.Length == 0 ? "(Default)" : n)}"] = Text(key.GetValue(n, null, RegistryValueOptions.DoNotExpandEnvironmentNames)); if (values.Count % 5000 == 0) progress(values.Count); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { unreadable++; }
            if (names.Length == 0 && children.Length == 0) values[path + "\\"] = "";
            foreach (var c in children)
                try { using var sub = key.OpenSubKey(c); if (sub is not null) Walk(sub, $"{path}\\{c}"); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { unreadable++; }
        }
    }

    /// <summary>Long values are shortened, with a checksum so that a change behind the cut still shows.</summary>
    internal static string Text(object? value)
    {
        var s = value switch
        {
            byte[] b => Convert.ToHexString(b),
            string[] many => string.Join(" | ", many),
            int i => $"{unchecked((uint)i)} (0x{i:x})",
            long l => $"{unchecked((ulong)l)} (0x{l:x})",
            _ => value?.ToString() ?? "",
        };
        return s.Length <= 400 ? s : $"{s[..400]}… [{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(s)))[..12]}]";
    }

    /// <summary>Reads the XML of "gpresult /x" or Get-GPOReport. Settings are named after their own name, not their position.</summary>
    public static Snapshot FromPolicyReport(string file)
    {
        if (new FileInfo(file).Length > 100 << 20) throw new InvalidDataException("The file is too large.");
        using var reader = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var root = XDocument.Load(reader).Root!;
        if (root.Name.LocalName is not ("Rsop" or "GPO" or "report")) throw new InvalidDataException("This is not a policy report.");
        var values = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Walk(XElement e, string path)
        {
            if (!e.HasElements) { Put(path, e.Value.Trim()); return; }
            foreach (var c in e.Elements())
            {
                if (c.Name.LocalName is "ReadTime" or "CreatedTime" or "ModifiedTime" or "SecurityDescriptor" or "Explain" or "EventsDetails" or "ExtensionStatus") continue;
                var own = c.Elements().FirstOrDefault(x => x.Name.LocalName is "Name" or "KeyName" or "SettingName" && !x.HasElements)?.Value.Trim() ?? c.Attribute("name")?.Value;
                Walk(c, $"{path}\\{c.Name.LocalName}{(own is null ? "" : $" [{own}]")}");
            }
        }
        void Put(string path, string value) { var p = path; for (var i = 2; values.ContainsKey(p); i++) p = $"{path} #{i}"; values[p] = value; }
        Walk(root, root.Name.LocalName);
        return new(Guid.NewGuid().ToString("N"), Path.GetFileNameWithoutExtension(file), root.Descendants().FirstOrDefault(x => x.Name.LocalName == "ComputerResults")?.Elements().FirstOrDefault(x => x.Name.LocalName == "Name")?.Value ?? "", System.IO.File.GetLastWriteTime(file), "gpresult", 0, true, values);
    }

    public static IReadOnlyList<Change> Compare(Snapshot before, Snapshot after)
    {
        var list = new List<Change>();
        foreach (var (path, old) in before.Values)
            if (!after.Values.TryGetValue(path, out var now)) list.Add(new(ChangeKind.Removed, path, old, null));
            else if (now != old) list.Add(new(ChangeKind.Changed, path, old, now));
        list.AddRange(after.Values.Where(v => !before.Values.ContainsKey(v.Key)).Select(v => new Change(ChangeKind.Added, v.Key, null, v.Value)));
        return [.. list.OrderBy(c => c.Path, StringComparer.OrdinalIgnoreCase)];
    }
}

/// <summary>Snapshots as compressed JSON files, which can be copied to another computer.</summary>
public sealed class SnapshotStore(string folder)
{
    public const string Extension = ".mihenk-kayit";
    private const long MaxUnpacked = 1L << 30;

    private string PathOf(string id) => id.Length == 32 && id.All(char.IsAsciiHexDigit) ? Path.Combine(folder, id + Extension) : throw new ArgumentException(id);

    public IReadOnlyList<SnapshotHead> List()
    {
        if (!Directory.Exists(folder)) return [];
        var list = new List<SnapshotHead>();
        foreach (var f in Directory.EnumerateFiles(folder, "*.head"))
            try { if (JsonSerializer.Deserialize<SnapshotHead>(File.ReadAllText(f)) is { } h && File.Exists(PathOf(h.Id))) list.Add(h); }
            catch (Exception e) when (e is JsonException or IOException or ArgumentException) { }
        return [.. list.OrderByDescending(h => h.Taken)];
    }

    public SnapshotHead Save(Snapshot s)
    {
        Directory.CreateDirectory(folder);
        Write(s, PathOf(s.Id));
        var head = new SnapshotHead(s.Id, s.Name, s.Machine, s.Taken, s.Scope, s.Values.Count, s.Complete);
        File.WriteAllText(Path.Combine(folder, s.Id + ".head"), JsonSerializer.Serialize(head));
        return head;
    }

    public Snapshot Load(string id) => Read(PathOf(id));

    public void Delete(string id) { File.Delete(PathOf(id)); File.Delete(Path.Combine(folder, id + ".head")); }

    public void Export(string id, string to) => File.Copy(PathOf(id), to, true);

    /// <summary>A file from elsewhere gets a new id, so it can never replace a snapshot that is already here.</summary>
    public SnapshotHead Import(string file) => Save(Read(file) with { Id = Guid.NewGuid().ToString("N") });

    private static void Write(Snapshot s, string path)
    {
        using (var gz = new GZipStream(File.Create(path + ".new"), CompressionLevel.Fastest)) JsonSerializer.Serialize(gz, s);
        File.Move(path + ".new", path, true);
    }

    private static Snapshot Read(string path)
    {
        using var gz = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
        try
        {
            var s = JsonSerializer.Deserialize<Snapshot>(new Limited(gz, MaxUnpacked));
            return s is { Values: not null } ? s with { Values = new(s.Values, StringComparer.OrdinalIgnoreCase) } : throw new InvalidDataException("This is not a snapshot.");
        }
        catch (JsonException e) { throw new InvalidDataException("This is not a snapshot.", e); }
    }

    /// <summary>Stops a small file that unpacks into something huge.</summary>
    private sealed class Limited(Stream inner, long left) : Stream
    {
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer) { var n = inner.Read(buffer); return (left -= n) < 0 ? throw new InvalidDataException("The file is too large.") : n; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
