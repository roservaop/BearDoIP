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
    public string? Frame { get; set; }
    public int Byte { get; set; }
    public int Ms { get; set; }
    public int TimeoutMs { get; set; } = 10000;
    public bool Optional { get; set; }

    [JsonIgnore] public string Kind => Type.Trim().ToLowerInvariant();

    /// <summary>Steps that change something in the vehicle.</summary>
    [JsonIgnore] public bool Writes => Kind is "write" or "routine" or "routineresult" or "ecureset"
        or "cleardtc" or "raw" or "security" or "rawframe";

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
            "security" => $"Acces securizat nivel {Value}",
            "raw" => $"Cerere brută {Data}",
            "rawframe" => $"Cadru CAN {Frame} = {Data}",
            "waitframe" => $"Aștept cadru {Frame}" + (string.IsNullOrEmpty(Expect) ? "" : $" cu {Expect} la octetul {Byte}"),
            "scan" => "Scanare topologie",
            "didscan" => $"Enumerare DID {Data}",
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
        if (Level > (int)FeatureCatalog.ImplementedLevel)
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
                case "rawframe":
                    if (HexUtil.ParseAddr(s.Frame) < 0) p.Add($"Pasul {n}: ID de cadru lipsă sau invalid.");
                    if (string.IsNullOrWhiteSpace(s.Data)) p.Add($"Pasul {n}: date de cadru lipsă.");
                    break;
                case "waitframe":
                    if (HexUtil.ParseAddr(s.Frame) < 0) p.Add($"Pasul {n}: ID de cadru lipsă sau invalid.");
                    break;
                case "didscan":
                    if (string.IsNullOrWhiteSpace(s.Data) || !s.Data.Contains('-'))
                        p.Add($"Pasul {n}: interval DID lipsă (ex. F180-F1FF).");
                    break;
                case "scan":
                case "session":
                case "testerpresent":
                case "ecureset":
                case "cleardtc":
                case "security":
                case "delay":
                case "message":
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
        using var stage = new StageLog(StageOf(def));
        void W(string m) { stage.Write(m); log(m); }

        W($"▶ {def.Title} — calculator 0x{ecu:X2}");
        bool done = false;
        try
        {
            uds.Select(ecu);
            AutoUnlock(uds, ctx, def, W, ct);

            for (int i = 0; i < def.Steps.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var s = def.Steps[i];
                var target = ecu;
                if (!string.IsNullOrEmpty(s.Ecu))
                {
                    target = ResolveEcu(s.Ecu, ctx, ecu, W);
                    if (target < 0)
                    {
                        if (s.Optional) { W($"   calculator „{s.Ecu}” negăsit — pas opțional, continui."); continue; }
                        W($"■ Calculatorul „{s.Ecu}” nu a fost găsit pe vehicul.");
                        return false;
                    }
                }
                uds.Select(target);
                W($"[{i + 1}/{def.Steps.Count}] {s.Describe()}");
                bool ok;
                try { ok = Exec(uds, ctx, s, target, ask, W, ct); }
                catch (FormatException ex) { W("   eroare date: " + ex.Message); ok = false; }
                if (ok) continue;
                if (s.Optional) { W("   (pas opțional — continui)"); continue; }
                W("■ Procedura s-a oprit la pasul " + (i + 1) + ".");
                return false;
            }
            done = true;
            W("✔ Procedura s-a încheiat cu succes.");
            return true;
        }
        finally
        {
            W(done ? "jurnal închis" : "jurnal închis după oprire");
            W("fișier: " + stage.Path);
        }
    }

    /// <summary>Stage file name from what the procedure does.</summary>
    private static string StageOf(ProcedureDef def) =>
        def.Steps.Any(s => s.Kind == "cleardtc") ? "stergere"
        : def.Category.Equals("Protocol", StringComparison.OrdinalIgnoreCase) ? "testare"
        : "comanda";

    /// <summary>
    /// Opens the extended session and unlocks the immobiliser before anything that writes, unless the
    /// procedure already carries its own security step. Failure is logged, not fatal.
    /// </summary>
    private static void AutoUnlock(UdsClient uds, DiagContext ctx, ProcedureDef def, Action<string> log, CancellationToken ct)
    {
        if (!def.Writes) return;
        if (def.Steps.Any(s => s.Kind == "security")) return;

        var target = ResolveEcu("role:Contact / imobilizator", ctx, -1, log);
        if (target < 0) { log("Auto-deblocare: modul de contact negăsit — continui fără."); return; }

        log("Auto-deblocare: pregătesc accesul securizat…");
        uds.Select(target);
        var s3 = uds.DiagnosticSession(3);
        if (!s3.Positive) { log("Auto-deblocare: sesiune extinsă refuzată (" + s3.Describe() + ")."); return; }
        ct.ThrowIfCancellationRequested();
        if (!SecurityService.Unlock(uds, ctx.Security, target, 0x39, log))
            log("Auto-deblocare: refuzată — comanda poate cere acces.");
    }

    /// <summary>
    /// Resolves a step target: "obd", "role:&lt;rol&gt;" (din topologia învățată) sau adresă hex.
    /// Întoarce -1 când se cere un rol care nu există pe vehicul.
    /// </summary>
    public static int ResolveEcu(string spec, DiagContext ctx, int fallback, Action<string>? log = null)
    {
        if (spec.Equals("obd", StringComparison.OrdinalIgnoreCase)) return ctx.DefaultEcu().Address;
        if (spec.StartsWith("role:", StringComparison.OrdinalIgnoreCase))
        {
            var role = spec[5..].Trim();
            var hit = ctx.Ecus.FirstOrDefault(e =>
                string.Equals(EcuRoles.Describe(e.SystemName), role, StringComparison.OrdinalIgnoreCase) ||
                e.Name.Contains(role, StringComparison.OrdinalIgnoreCase));
            if (hit != null) return hit.Address;
            log?.Invoke($"   niciun calculator pentru rolul „{role}”.");
            return -1;
        }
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
                var data = r.Raw.Length > 3 ? r.Raw[3..] : Array.Empty<byte>();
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
            case "rawframe":
            {
                var fid = HexUtil.ParseAddr(s.Frame);
                if (fid < 0) { log("   ID de cadru invalid."); return false; }
                var payload = HexUtil.Parse(s.Data);
                if (!uds.SendRawFrame(fid, payload)) { log("   " + uds.LastRawError); return false; }
                log("   TX cadru " + HexUtil.Of(payload));
                return true;
            }
            case "waitframe":
            {
                var fid = HexUtil.ParseAddr(s.Frame);
                if (fid < 0) { log("   ID de cadru invalid."); return false; }
                if (uds.WaitRawFrame(fid, HexUtil.Parse(s.Expect), Math.Max(0, s.Byte), s.TimeoutMs))
                { log("   cadru confirmat."); return true; }
                log("   cadru neconfirmat" + (uds.LastRawError.Length > 0 ? " — " + uds.LastRawError : ""));
                return false;
            }
            case "scan":
            {
                if (ctx.Session is not { } sess) { log("   fără sesiune."); return false; }
                var list = EcuScanner.Scan(uds, sess, ctx.Profile, ctx.EcuNames, new Progress<ScanProgress>(), ct, log);
                ctx.Ecus.Clear();
                foreach (var e in list) ctx.Ecus.Add(e);
                log($"   scanare: {list.Count} calculatoare.");
                return list.Count > 0;
            }
            case "didscan":
            {
                var parts = (s.Data ?? "").Split('-');
                if (parts.Length != 2) { log("   interval DID invalid."); return false; }
                var from = HexUtil.ParseInt(parts[0]);
                var to = HexUtil.ParseInt(parts[1]);
                if (from <= 0 || to < from) { log("   interval DID invalid."); return false; }
                var timeout = s.TimeoutMs is > 0 and <= 2000 ? s.TimeoutMs : 150;
                var hits = DidScanner.Scan(uds, ecu, from, to, timeout, new Progress<ScanProgress>(), ct, log);
                DidDatabase.Remember(ctx.Profile?.Series ?? "", ecu, hits);
                return true;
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
