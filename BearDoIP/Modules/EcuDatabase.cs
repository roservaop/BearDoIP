using System.Text.Json;
using BearDoIP.Core;

namespace BearDoIP.Modules;

/// <summary>
/// Learned ECU map per series. Keeps what a scan actually found so the next run starts from known
/// addresses instead of sweeping the whole range again. Purely additive: a missing file means empty.
/// </summary>
public static class EcuDatabase
{
    private sealed class Entry
    {
        public int Address { get; set; }
        public string Name { get; set; } = "";
        public string SystemName { get; set; } = "";
        public string Role { get; set; } = "";
        public string PartNumber { get; set; } = "";
        public string LastSeen { get; set; } = "";
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static string Root => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BearDoIP", "ecus");

    private static string FileFor(string series)
    {
        var s = string.IsNullOrWhiteSpace(series) ? "unknown" : series.Trim();
        foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return Path.Combine(Root, s + ".json");
    }

    /// <summary>Known ECUs of a series, by address. Empty on first run.</summary>
    public static Dictionary<int, EcuInfo> Load(string series)
    {
        var map = new Dictionary<int, EcuInfo>();
        try
        {
            var path = FileFor(series);
            if (!File.Exists(path)) return map;
            var entries = JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(path), Json) ?? new();
            foreach (var e in entries.Where(e => e.Address > 0))
                map[e.Address] = new EcuInfo
                {
                    Address = e.Address,
                    Name = string.IsNullOrWhiteSpace(e.Name) ? $"Calculator 0x{e.Address:X2}" : e.Name,
                    HasExplicitName = true,
                    SystemName = e.SystemName,
                    PartNumber = e.PartNumber,
                    State = "cunoscut",
                };
        }
        catch { }
        return map;
    }

    /// <summary>Merges the result of a scan into the series map.</summary>
    public static void Remember(string series, IEnumerable<EcuInfo> ecus)
    {
        if (string.IsNullOrWhiteSpace(series)) return;
        try
        {
            var map = Load(series);
            var stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            foreach (var e in ecus)
            {
                if (e.Address <= 0) continue;
                var name = e.Name;
                if (string.IsNullOrWhiteSpace(name) || name.StartsWith("Calculator ", StringComparison.Ordinal))
                    name = map.GetValueOrDefault(e.Address)?.Name ?? "";
                map[e.Address] = new EcuInfo
                {
                    Address = e.Address,
                    Name = name,
                    HasExplicitName = true,
                    SystemName = e.SystemName,
                    PartNumber = e.PartNumber,
                    State = stamp,
                };
            }

            Directory.CreateDirectory(Root);
            var entries = map.Values
                .OrderBy(e => e.Address)
                .Select(e => new Entry
                {
                    Address = e.Address,
                    Name = e.Name,
                    SystemName = e.SystemName,
                    Role = EcuRoles.Describe(e.SystemName) ?? "",
                    PartNumber = e.PartNumber,
                    LastSeen = e.State,
                })
                .ToList();
            File.WriteAllText(FileFor(series), JsonSerializer.Serialize(entries, Json));
        }
        catch { }
    }
}
