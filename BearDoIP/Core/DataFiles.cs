using System.Text.Json;

namespace BearDoIP.Core;

/// <summary>
/// User-editable data lives in Documents\BearDoIP so it survives updates of the .exe:
///   proceduri\  service procedures (JSON)       valori\      OEM live-data DIDs (JSON)
///   coduri\     OEM DTC descriptions (JSON)     rapoarte\    generated reports
///   inregistrari\ live-data CSV + UDS traces
/// Files whose name starts with "_" are templates and are ignored by the loaders.
/// </summary>
public static class DataFiles
{
    public static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "BearDoIP");

    public static string Procedures => Path.Combine(Root, "proceduri");
    public static string LiveDefs => Path.Combine(Root, "valori");
    public static string DtcDefs => Path.Combine(Root, "coduri");
    public static string Reports => Path.Combine(Root, "rapoarte");
    public static string Recordings => Path.Combine(Root, "inregistrari");
    public static string EcuNames => Path.Combine(Root, "calculatoare");

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static void EnsureDefaults()
    {
        foreach (var d in new[] { Root, Procedures, LiveDefs, DtcDefs, Reports, Recordings, EcuNames, Path.Combine(Root, "topologie") })
            Directory.CreateDirectory(d);

        WriteIfMissing(Path.Combine(Procedures, "_SABLON_procedura.json"), Templates.Procedure);
        WriteIfMissing(Path.Combine(Procedures, "generic_obd_stergere.json"), Templates.ObdClear);
        WriteIfMissing(Path.Combine(Procedures, "generic_test_comunicare.json"), Templates.CommTest);
        WriteIfMissing(Path.Combine(Procedures, "generic_restart_calculator.json"), Templates.EcuRestart);
        WriteIfMissing(Path.Combine(LiveDefs, "_SABLON_valori.json"), Templates.LiveDefs);
        WriteIfMissing(Path.Combine(DtcDefs, "_SABLON_coduri.json"), Templates.DtcDefs);
        WriteIfMissing(Path.Combine(EcuNames, "_SABLON_calculatoare.json"), Templates.EcuNames);
        WriteIfMissing(Path.Combine(Root, "CITESTE-MA.txt"), Templates.Readme);
        SeedBundled();
    }

    private static void SeedBundled()
    {
        foreach (var (sub, dest) in new[] { ("proceduri", Procedures), ("valori", LiveDefs), ("coduri", DtcDefs), ("calculatoare", EcuNames) })
        {
            var dir = Path.Combine(AppContext.BaseDirectory, "Date", sub);
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.GetFiles(dir, "*.json"))
            {
                var target = Path.Combine(dest, Path.GetFileName(file));
                if (!File.Exists(target)) File.Copy(file, target, false);
            }
        }
    }

    /// <summary>JSON files of a folder, templates ("_*.json") excluded.</summary>
    public static IEnumerable<string> JsonFiles(string dir) =>
        Directory.Exists(dir)
            ? Directory.GetFiles(dir, "*.json").Where(f => !Path.GetFileName(f).StartsWith("_")).OrderBy(f => f)
            : Enumerable.Empty<string>();

    public static void OpenFolder(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dir) { UseShellExecute = true });
        }
        catch { /* ignore */ }
    }

    public static void OpenFile(string file)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file) { UseShellExecute = true }); }
        catch { /* ignore */ }
    }

    private static void WriteIfMissing(string path, string content)
    {
        try { if (!File.Exists(path)) File.WriteAllText(path, content, System.Text.Encoding.UTF8); }
        catch { /* read-only Documents? the app still works with built-in data */ }
    }
}
