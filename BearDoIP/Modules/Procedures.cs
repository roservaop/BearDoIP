using System.Text.Json;
using System.Text.Json.Serialization;
using BearDoIP.Core;
using BearDoIP.Uds;

namespace BearDoIP.Modules;

public sealed class ProcStep
{
    public string Type { get; set; } = "";
    public int Value { get; set; }
    public string? Did { get; set; }
    public string? Rid { get; set; }
    public int Sub { get; set; } = 1;
    public string? Data { get; set; }
    public string? Expect { get; set; }
    public string? Text { get; set; }
    public string? Note { get; set; }
    public string? Ecu { get; set; }
    public int Ms { get; set; }
    public int TimeoutMs { get; set; } = 10000;
    public bool Optional { get; set; }

    [JsonIgnore] public string Kind => Type.Trim().ToLowerInvariant();

    /// <summary>Steps that change something in the vehicle.</summary>
    [JsonIgnore] public bool Writes => Kind is "write" or "routine" or "routineresult" or "ecureset"
        or "cleardtc" or "raw" or "security";

    public string Describe()
    {
        var s = Kind switch
        {
            "session" => $"Sesiune diagnoză 0x{Value:X2}",
            "testerpresent" => "Tester present",
            "read" => $"Citire DID {Did}",
            "write" => $"Scriere DID {Did} = {Data}",
            "routine" => $"Rutină {Rid} (sub {Sub:X2}) {Data}",
            "routineresult" => $"Așteptare rezultat rutină {Rid}",
            "ecureset" => $"Reset calculator 0x{Value:X2}",
            "cleardtc" => "Ștergere coduri",
            "security" => $"Acces securizat nivel {Value} (NIVEL 3)",
            "raw" => $"Cerere brută {Data}",
            "delay" => $"Pauză {Ms} ms",
            "message" => $"Mesaj: {Text}",
            _ => $"Pas necunoscut „{Type}”",
        };
        if (!string.IsNullOrEmpty(Ecu)) s += $"  [calculator {Ecu}]";
        if (Optional) s += "  (opțional)";
        return s;
    }
}

public sealed class ProcedureDef
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Category { get; set; } = "Resetări service";
    public string Brand { get; set; } = "*";
    public int Level { get; set; } = 1;
    public bool Validated { get; set; }
    public string Ecu { get; set; } = "ask";
    public string Description { get; set; } = "";
    public List<string> Preconditions { get; set; } = new();
    public List<ProcStep> Steps { get; set; } = new();

    [JsonIgnore] public string SourceFile { get; set; } = "";
    [JsonIgnore] public bool Writes => Steps.Any(s => s.Writes);
    [JsonIgnore] public string Subtitle =>
        $"{Category} · {(Brand == "*" ? "toate mărcile" : Brand)} · nivel {Level}" + (Validated ? " · validată" : " · NEVALIDATĂ");
    [JsonIgnore] public IEnumerable<string> StepTexts => Steps.Select((s, i) => $"{i + 1}. {s.Describe()}");

    public override string ToString() => Title;

    /// <summary>Structural problems that prevent running (missing ids, bad hex, unknown types…).</summary>
    public List<string> Problems()
    {
        var p = new List<string>();
        if (Steps.Count == 0) p.Add("Procedura nu are pași.");
        bool advancedReadOnly = Level == 2 && Steps.Count > 0 &&
            Steps.All(s => (s.Kind is "read" or "message" or "delay") && string.IsNullOrWhiteSpace(s.Ecu)) &&
            Steps[0].Kind == "read" && HexUtil.ParseInt(Steps[0].Did) == 0xF100 && !Steps[0].Optional &&
            !string.IsNullOrWhiteSpace(Steps[0].Expect);
        if (Writes && (!Validated || Id.StartsWith("w907", StringComparison.OrdinalIgnoreCase)))
            p.Add("Procedura cu scriere nu este aprobată în acest build.");
        if (Level < 1 || (Level > (int)FeatureCatalog.ImplementedLevel && !advancedReadOnly))
            p.Add($"Procedura este de nivel {Level}; nivelul implementat acum este {(int)FeatureCatalog.ImplementedLevel}.");
        for (int i = 0; i < Steps.Count; i++)
        {
            var s = Steps[i];
            var n = i + 1;
            switch (s.Kind)
            {
                case "read":
                case "write":
                    if (HexUtil.ParseInt(s.Did) <= 0) p.Add($"Pasul {n}: DID lipsă sau 0x0000 (de completat).");
                    break;
                case "routine":
                case "routineresult":
                    if (HexUtil.ParseInt(s.Rid) <= 0) p.Add($"Pasul {n}: RID lipsă sau 0x0000 (de completat).");
                    break;
                case "raw":
                    if (string.IsNullOrWhiteSpace(s.Data)) p.Add($"Pasul {n}: cerere brută goală.");
                    break;
                case "session": case "testerpresent": case "ecureset": case "cleardtc":
                case "security": case "delay": case "message":
                    break;
                default:
                    p.Add($"Pasul {n}: tip necunoscut „{s.Type}”.");
                    break;
            }
            try { HexUtil.Parse(s.Data); HexUtil.Parse(s.Expect); }
            catch (FormatException ex) { p.Add($"Pasul {n}: {ex.Message}"); }
        }
        return p;
    }
}

public sealed class ProcedureLibrary
{
    public List<ProcedureDef> All { get; } = new();
    public List<string> LoadErrors { get; } = new();

    public ProcedureLibrary() => Reload();

    public void Reload()
    {
        All.Clear();
        LoadErrors.Clear();
        foreach (var f in DataFiles.JsonFiles(DataFiles.Procedures))
        {
            try
            {
                var def = JsonSerializer.Deserialize<ProcedureDef>(File.ReadAllText(f), DataFiles.Json);
                if (def == null) continue;
                def.SourceFile = f;
                if (string.IsNullOrWhiteSpace(def.Title)) def.Title = Path.GetFileNameWithoutExtension(f);
                All.Add(def);
            }
            catch (Exception ex) { LoadErrors.Add($"{Path.GetFileName(f)}: {ex.Message}"); }
        }
    }
}

/// <summary>Executes a <see cref="ProcedureDef"/> step by step on the bus thread.</summary>
public static class ProcedureRunner
{
    /// <param name="ask">Shows a Yes/No question to the user (marshalled to the UI by the caller).</param>
    public static bool Run(UdsClient uds, DiagContext ctx, ProcedureDef def, int ecu,
        Func<string, bool> ask, Action<string> log, CancellationToken ct)
    {
        var problems = def.Problems();
        if (problems.Count != 0) { foreach (var problem in problems) log(problem); return false; }
        if (def.Id.StartsWith("w907", StringComparison.OrdinalIgnoreCase) &&
            (!W907Identity.IsKnownVin(ctx.Vin) || ctx.Profile.Brand != "Mercedes-Benz"))
        { log("Identificare W907 neconfirmată; verificarea a fost blocată."); return false; }
        if (def.Level == 2 && (ctx.Session?.Kind != BearDoIP.Transport.TransportKind.J2534 || ecu <= 0xFFFF))
        { log("Verificarea de nivel 2 cere perechea CAN validată."); return false; }
        if (!uds.TrySelect(ecu, log)) return false;
        log($"▶ {def.Title} — calculator 0x{ecu:X2}");
        for (int i = 0; i < def.Steps.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var s = def.Steps[i];
            var target = string.IsNullOrEmpty(s.Ecu) ? ecu : ResolveEcu(s.Ecu, ctx, ecu);
            if (!uds.TrySelect(target, log)) return false;
            log($"[{i + 1}/{def.Steps.Count}] {s.Describe()}");
            bool ok;
            try { ok = Exec(uds, ctx, s, target, ask, log, ct); }
            catch (FormatException ex) { log("   eroare date: " + ex.Message); ok = false; }
            if (ok) continue;
            if (s.Optional) { log("   (pas opțional — continui)"); continue; }
            log("■ Procedura s-a oprit la pasul " + (i + 1) + ".");
            return false;
        }
        log("✔ Procedura s-a încheiat cu succes.");
        return true;
    }

    public static int ResolveEcu(string spec, DiagContext ctx, int fallback)
    {
        if (spec.Equals("obd", StringComparison.OrdinalIgnoreCase)) return ctx.DefaultEcu().Address;
        var v = HexUtil.ParseAddr(spec);
        return v >= 0 ? v : fallback;
    }

    private static bool Exec(UdsClient uds, DiagContext ctx, ProcStep s, int ecu,
        Func<string, bool> ask, Action<string> log, CancellationToken ct)
    {
        UdsResponse r;
        switch (s.Kind)
        {
            case "session":
                r = uds.DiagnosticSession(s.Value);
                return Report(r, log);
            case "testerpresent":
                r = uds.TesterPresent();
                return Report(r, log);
            case "read":
            {
                var did = HexUtil.ParseInt(s.Did);
                r = uds.ReadDid(did);
                if (!Report(r, log)) return false;
                if (r.Raw.Length < 3 || ((r.Raw[1] << 8) | r.Raw[2]) != did)
                { log("Răspuns DID nepotrivit."); return false; }
                var data = r.Raw[3..];
                log("   = " + HexUtil.TextOrHex(data));
                return Expect(data, s.Expect, log);
            }
            case "write":
                r = uds.WriteDid(HexUtil.ParseInt(s.Did), HexUtil.Parse(s.Data));
                return Report(r, log);
            case "routine":
            {
                r = uds.RoutineControl(s.Sub, HexUtil.ParseInt(s.Rid), HexUtil.Parse(s.Data));
                if (!Report(r, log)) return false;
                var status = r.Raw.Length > 4 ? r.Raw[4..] : Array.Empty<byte>();
                if (status.Length > 0) log("   stare rutină: " + HexUtil.Of(status));
                return Expect(status, s.Expect, log);
            }
            case "routineresult":
            {
                var rid = HexUtil.ParseInt(s.Rid);
                var expect = HexUtil.Parse(s.Expect);
                var until = Environment.TickCount64 + s.TimeoutMs;
                while (Environment.TickCount64 < until)
                {
                    ct.ThrowIfCancellationRequested();
                    r = uds.RoutineControl(0x03, rid, Array.Empty<byte>());
                    if (r.Positive)
                    {
                        var status = r.Raw.Length > 4 ? r.Raw[4..] : Array.Empty<byte>();
                        log("   stare: " + (status.Length > 0 ? HexUtil.Of(status) : "(fără date)"));
                        if (expect.Length == 0 || StartsWith(status, expect)) return true;
                    }
                    else if (r.Nrc != 0x24 && r.Nrc != 0x21) { log("   " + r.Describe()); return false; }
                    uds.TesterPresent(1000);
                    ct.WaitHandle.WaitOne(500);
                }
                log("   timp expirat așteptând rezultatul rutinei.");
                return false;
            }
            case "ecureset":
                r = uds.EcuReset(s.Value == 0 ? 1 : s.Value);
                return Report(r, log);
            case "cleardtc":
                r = DtcService.Clear(uds);
                return Report(r, log);
            case "security":
                return SecurityService.Unlock(uds, ctx.Security, ecu, s.Value == 0 ? 1 : s.Value, log);
            case "raw":
            {
                var req = HexUtil.Parse(s.Data);
                r = uds.Send(req);
                if (!Report(r, log)) return false;
                return Expect(r.Raw.Length > 1 ? r.Raw[1..] : Array.Empty<byte>(), s.Expect, log);
            }
            case "delay":
                ct.WaitHandle.WaitOne(Math.Max(0, s.Ms));
                ct.ThrowIfCancellationRequested();
                return true;
            case "message":
                if (ask(s.Text ?? "Continui?")) return true;
                log("   anulat de utilizator.");
                return false;
            default:
                log("   tip de pas necunoscut.");
                return false;
        }
    }

    private static bool Report(UdsResponse r, Action<string> log)
    {
        log("   " + (r.Positive ? "OK  " + r.ToHex() : r.Describe()));
        return r.Positive;
    }

    private static bool Expect(byte[] data, string? expectHex, Action<string> log)
    {
        var exp = HexUtil.Parse(expectHex);
        if (exp.Length == 0) return true;
        if (StartsWith(data, exp)) return true;
        log($"   valoare neașteptată (aștept {HexUtil.Of(exp)}).");
        return false;
    }

    private static bool StartsWith(byte[] data, byte[] prefix) =>
        data.Length >= prefix.Length && data.Take(prefix.Length).SequenceEqual(prefix);
}
