using System.Text.Json;
using BearDoIP.Core;

namespace BearDoIP.Modules;

/// <summary>DTC descriptions: OEM files from Documents\BearDoIP\coduri first, then the SAE generic list.</summary>
public sealed class DtcDatabase
{
    private sealed class DtcFile
    {
        public string Brand { get; set; } = "*";
        public Dictionary<string, string> Codes { get; set; } = new();
    }

    private readonly List<(string Brand, bool W907, Dictionary<string, string> Codes)> _oem = new();
    public List<string> LoadErrors { get; } = new();
    public int OemCount => _oem.Sum(x => x.Codes.Count);

    public DtcDatabase() => Reload();

    public void Reload()
    {
        _oem.Clear();
        LoadErrors.Clear();
        foreach (var f in DataFiles.JsonFiles(DataFiles.DtcDefs))
        {
            try
            {
                var df = JsonSerializer.Deserialize<DtcFile>(File.ReadAllText(f), DataFiles.Json);
                if (df == null) continue;
                var dict = new Dictionary<string, string>(df.Codes, StringComparer.OrdinalIgnoreCase);
                _oem.Add((df.Brand, Path.GetFileName(f).Contains("w907", StringComparison.OrdinalIgnoreCase), dict));
            }
            catch (Exception ex) { LoadErrors.Add($"{Path.GetFileName(f)}: {ex.Message}"); }
        }
    }

    public string Describe(string code, int ftb, string brand, string vin = "")
    {
        if (brand.Equals("Mercedes-Benz", StringComparison.OrdinalIgnoreCase) && W177Identity.Describe(vin, code, ftb) is string w177Label)
            return w177Label;
        foreach (var (b, w907, codes) in _oem)
        {
            if (b != "*" && !b.Equals(brand, StringComparison.OrdinalIgnoreCase)) continue;
            if (w907 && !W907Identity.IsKnownVin(vin)) continue;
            if (ftb >= 0 && codes.TryGetValue($"{code}-{ftb:X2}", out var s1)) return s1;
            if (codes.TryGetValue(code, out var s2)) return s2;
        }
        if (GenericDtcs.Map.TryGetValue(code, out var g)) return g;
        return code.Length == 5 && (code[1] == '1' || code[1] == '3')
            ? "Cod specific producătorului — descriere în fișierele OEM (coduri\\)."
            : "Descriere indisponibilă.";
    }
}
