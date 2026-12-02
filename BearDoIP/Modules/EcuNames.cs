using System.Text.Json;
using BearDoIP.Core;
using BearDoIP.Uds;

namespace BearDoIP.Modules;

/// <summary>
/// ECU names per brand and address, from Documents\BearDoIP\calculatoare\*.json.
/// Filled from validated data (Xentry/ESI comparison, ODX) or with "Salvează numele" in the app.
/// Nothing is invented: an unknown address keeps the name the ECU itself reports.
/// </summary>
public sealed class EcuNameLibrary
{
    private sealed class NameFile
    {
        public string Brand { get; set; } = "*";
        public Dictionary<string, string> Ecus { get; set; } = new();
    }

    private readonly List<(string Brand, bool W907, Dictionary<int, string> Map)> _files = new();
    public List<string> LoadErrors { get; } = new();

    public EcuNameLibrary() => Reload();

    public static string AddrKey(int a) => a > 0xFFFF ? $"0x{a >> 16:X3}/0x{a & 0xFFFF:X3}" : $"0x{a:X2}";

    public static string UserFile(string brand) =>
        Path.Combine(DataFiles.EcuNames, $"nume_{ReportWriter.SafeName(brand == "*" ? "generic" : brand)}.json");

    public void Reload()
    {
        _files.Clear();
        LoadErrors.Clear();
        foreach (var f in DataFiles.JsonFiles(DataFiles.EcuNames))
        {
            try
            {
                var nf = JsonSerializer.Deserialize<NameFile>(File.ReadAllText(f), DataFiles.Json);
                if (nf == null) continue;
                var map = new Dictionary<int, string>();
                foreach (var (k, v) in nf.Ecus)
                {
                    var a = HexUtil.ParseAddr(k);
                    if (a >= 0 && !string.IsNullOrWhiteSpace(v)) map[a] = v.Trim();
                }
                _files.Add((nf.Brand, Path.GetFileName(f).Contains("w907", StringComparison.OrdinalIgnoreCase), map));
            }
            catch (Exception ex) { LoadErrors.Add($"{Path.GetFileName(f)}: {ex.Message}"); }
        }
    }

    public string? Lookup(string brand, int addr, string vin = "")
    {
        foreach (var (b, w907, map) in _files)
        {
            if (b != "*" && !b.Equals(brand, StringComparison.OrdinalIgnoreCase)) continue;
            if (w907 && !W907Identity.IsKnownVin(vin)) continue;
            if (map.TryGetValue(addr, out var n)) return n;
            // a file keyed by the response id alone ("0x7E8") also matches the pair "0x7E0/0x7E8"
            if (addr > 0xFFFF && map.TryGetValue(addr & 0xFFFF, out var n2)) return n2;
        }
        return null;
    }

    /// <summary>Stores a name in the user file of this brand (nume_&lt;brand&gt;.json) and reloads.</summary>
    public void Save(string brand, int addr, string name)
    {
        Directory.CreateDirectory(DataFiles.EcuNames);
        var file = UserFile(brand);
        NameFile nf;
        try { nf = File.Exists(file) ? JsonSerializer.Deserialize<NameFile>(File.ReadAllText(file), DataFiles.Json) ?? new NameFile() : new NameFile(); }
        catch { nf = new NameFile(); }
        nf.Brand = brand;
        nf.Ecus[AddrKey(addr)] = name.Trim();
        File.WriteAllText(file, JsonSerializer.Serialize(nf, new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }));
        Reload();
    }

    /// <summary>OBD mode 09 PID 0A (SAE J1979 "ECU name", e.g. "ECM-EngineControl") → readable Romanian name.</summary>
    public static string? ReadObdName(UdsClient uds)
    {
        var r = uds.Send(new byte[] { 0x09, 0x0A }, 800);
        if (!r.Positive || r.Raw.Length < 5 || r.Raw[1] != 0x0A) return null;
        var start = r.Raw[2] == 0x01 ? 3 : 2; // skip "number of data items"
        var txt = new string(r.Raw.Skip(start).Select(b => b == 0 ? ' ' : (b >= 0x20 && b <= 0x7E ? (char)b : ' ')).ToArray());
        txt = string.Join(" ", txt.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (txt.Length == 0) return null;
        var acronym = txt.Split(' ', '-')[0].ToUpperInvariant();
        return Roles.TryGetValue(acronym, out var ro) ? $"{ro} ({txt})" : txt;
    }

    /// <summary>
    /// Mercedes part number (DID F111, e.g. "6549011400" = A 654 901 14 00): the first three digits are the
    /// series it belongs to. Engine (OM6xx diesel → CDI, M2xx petrol → ME) and gearbox series identify
    /// the engine/transmission ECUs without OEM data. Anything else stays unknown (returns null).
    /// </summary>
    public static string? FromMercedesPartNumber(string partNumber)
    {
        var digits = new string(partNumber.Where(char.IsDigit).ToArray());
        if (digits.Length < 10) return null;
        var series = digits[..3];
        var pn = $"A {digits[..3]} {digits[3..6]} {digits[6..8]} {digits[8..10]}";
        if (Gearboxes.TryGetValue(series, out var g)) return $"VGS – cutie de viteze {g} ({pn})";
        if (DieselEngines.Contains(series)) return $"CDI – motor OM{series} ({pn})";
        if (PetrolEngines.Contains(series)) return $"ME – motor M{series} ({pn})";
        return null;
    }

    private static readonly HashSet<string> DieselEngines = new()
        { "607", "622", "626", "640", "642", "646", "651", "654", "656", "668" };

    private static readonly HashSet<string> PetrolEngines = new()
        { "133", "139", "157", "176", "177", "178", "256", "260", "264", "266", "270", "271", "272", "273", "274", "276", "278", "279", "282" };

    private static readonly Dictionary<string, string> Gearboxes = new()
    {
        ["722"] = "7G-TRONIC",
        ["724"] = "7G-DCT",
        ["725"] = "9G-TRONIC",
    };

    private static readonly Dictionary<string, string> Roles = new()
    {
        ["ECM"] = "Motor",
        ["PCM"] = "Motor + transmisie",
        ["TCM"] = "Cutie de viteze",
        ["HPCM"] = "Control hibrid",
        ["HCU"] = "Control hibrid",
        ["BECM"] = "Baterie înaltă tensiune",
        ["GPCM"] = "Bujii incandescente",
        ["DPFC"] = "Filtru particule",
        ["RDCM"] = "Reductant / AdBlue",
        ["FICM"] = "Injecție",
    };
}
