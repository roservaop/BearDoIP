using System.Text.Json;

namespace BearDoIP.Modules;

/// <summary>Learned DID map per series, filled by <see cref="DidScanner"/>. Additive and fault tolerant.</summary>
public static class DidDatabase
{
    public sealed class Entry
    {
        public int Address { get; set; }
        public int Did { get; set; }
        public string Hex { get; set; } = "";
        public int Nrc { get; set; } = -1;
        public string LastSeen { get; set; } = "";
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static string Root => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BearDoIP", "dids");

    private static string FileFor(string series)
    {
        var s = string.IsNullOrWhiteSpace(series) ? "unknown" : series.Trim();
        foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return Path.Combine(Root, s + ".json");
    }

    public static Dictionary<(int Address, int Did), Entry> Load(string series)
    {
        var map = new Dictionary<(int, int), Entry>();
        try
        {
            var path = FileFor(series);
            if (!File.Exists(path)) return map;
            foreach (var e in JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(path), Json) ?? new())
                map[(e.Address, e.Did)] = e;
        }
        catch { }
        return map;
    }

    public static void Remember(string series, int address, IEnumerable<DidScanner.Hit> hits)
    {
        if (string.IsNullOrWhiteSpace(series)) return;
        try
        {
            var map = Load(series);
            var stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            foreach (var h in hits)
                map[(address, h.Did)] = new Entry
                {
                    Address = address,
                    Did = h.Did,
                    Hex = h.Ok ? Convert.ToHexString(h.Data) : "",
                    Nrc = h.Nrc,
                    LastSeen = stamp,
                };

            Directory.CreateDirectory(Root);
            var list = map.Values.OrderBy(e => e.Address).ThenBy(e => e.Did).ToList();
            File.WriteAllText(FileFor(series), JsonSerializer.Serialize(list, Json));
        }
        catch { }
    }
}
