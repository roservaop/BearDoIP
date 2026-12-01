using System.Text.Json;
using BearDoIP.Core;
using BearDoIP.Uds;

namespace BearDoIP.Modules;

internal static class EcuRoutes
{
    // Separate by profile and transport: a CAN response ID is not a DoIP logical address.
    public static Dictionary<int, string> Load(string profile, bool doip, bool extended)
    {
        var mode = doip ? "doip" : "can";
        var path = Path.Combine(DataFiles.Root, "topologie", $"{profile}-{mode}.json");
        var routes = new Dictionary<int, string>();
        if (!File.Exists(path)) return routes;
        var entries = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path), DataFiles.Json)
            ?? throw new InvalidDataException($"Fișier gol: {path}");
        foreach (var (key, name) in entries)
        {
            var parts = key.Split('/', StringSplitOptions.TrimEntries);
            var limits = doip ? new[]{65535} : extended ? new[]{255} : new[]{2047,2047};
            if (parts.Length != limits.Length || parts.Where((p,i) =>
                !int.TryParse(p.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? p[2..] : p,
                    System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture,
                    out var n) || n <= 0 || n > limits[i]).Any() || string.IsNullOrWhiteSpace(name))
                throw new InvalidDataException($"Rută invalidă în {path}: {key}");
            routes.Add(HexUtil.ParseAddr(key), name.Trim());
        }
        return routes;
    }
}
