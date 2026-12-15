using System.Text;
using BearDoIP.Core;
using BearDoIP.Obd;
using BearDoIP.Uds;

namespace BearDoIP.Modules;

public sealed record DtcReadResult(List<Dtc> Codes, string? Error, bool ViaObd, int Total = 0, string Raw = "");

/// <summary>Read / clear DTCs, freeze frame and extended data. UDS first, OBD fallback.</summary>
public static class DtcService
{
    public static DtcReadResult Read(UdsClient uds, bool includeInactive)
    {
        var r = uds.ReadDtcByStatus(0xFF);
        if (r.Positive)
        {
            if (!DtcCodec.IsUdsReport(r.Raw)) return new(new(), "Răspuns DTC invalid: " + r.ToHex(), false);
            var all = DtcCodec.ParseUds(r.Raw);
            var list = includeInactive ? all : all.Where(d => DtcCodec.IsRelevant(d.Status)).ToList();
            return new DtcReadResult(list, null, false, all.Count, HexUtil.Of(r.Raw.Take(40).ToArray()));
        }
        if (r.Nrc is 0x7F or 0x11 or 0x22)
        {
            // ECU care cere sesiune extinsă pentru coduri: o deschide, reîncearcă o dată, revine.
            var open = uds.DiagnosticSession(3);
            if (open.Positive)
            {
                var again = uds.ReadDtcByStatus(0xFF);
                if (again.Positive && DtcCodec.IsUdsReport(again.Raw))
                {
                    var all2 = DtcCodec.ParseUds(again.Raw);
                    var list2 = includeInactive ? all2 : all2.Where(d => DtcCodec.IsRelevant(d.Status)).ToList();
                    uds.DiagnosticSession(1);
                    return new DtcReadResult(list2, null, false, all2.Count, HexUtil.Of(again.Raw.Take(40).ToArray()));
                }
                r = again;
            }
        }
        if (r.NoResponse || r.Nrc == 0x11)
        {
            var o3 = uds.Send(new byte[] { 0x03 }, 1500);
            if (o3.Positive && DtcCodec.IsObdReport(o3.Raw))
            {
                var l = DtcCodec.ParseObd(o3.Raw, 0x08);
                var o7 = uds.Send(new byte[] { 0x07 }, 1500);
                if (o7.Positive && DtcCodec.IsObdReport(o7.Raw))
                    l.AddRange(DtcCodec.ParseObd(o7.Raw, 0x04).Where(x => l.All(y => y.Raw3 != x.Raw3)));
                return new DtcReadResult(l, null, true, l.Count, HexUtil.Of(o3.Raw));
            }
        }
        return new DtcReadResult(new List<Dtc>(), r.Describe(), false);
    }

    public static DtcEntry ToEntry(DiagContext ctx, EcuInfo ecu, Dtc d, bool viaObd) => new()
    {
        EcuAddress = ecu.Address,
        EcuText = ecu.Display,
        Raw3 = d.Raw3,
        Status = d.Status,
        Code = d.Code,
        Ftb = viaObd ? "" : d.Ftb.ToString("X2"),
        FtbText = viaObd ? "" : DtcCodec.FtbText(d.Ftb),
        Description = ctx.DtcDb.Describe(d.Code, viaObd ? -1 : d.Ftb, ctx.Profile.Brand),
        StateText = viaObd ? (d.Status == 0x04 ? "În așteptare" : "Memorat") : DtcCodec.StateText(d.Status),
        ViaObd = viaObd,
    };

    /// <summary>Reads every ECU (or the default OBD ECU) and refills <c>ctx.Dtcs</c>.</summary>
    public static async Task ReadAllAsync(DiagContext ctx, bool includeInactive,
        IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        var s = ctx.Session;
        if (s == null) return;
        if (ctx.Ecus.Count == 0)
        {
            const string message = "Niciun ECU identificat. Rulează scanarea calculatoarelor din Vehicul.";
            ctx.Log(message);
            progress?.Report(new ScanProgress(100, message));
            return;
        }
        var ecus = ctx.Ecus.ToList();
        ctx.Dtcs.Clear();
        foreach (var ecu in ecus) { ecu.DtcCount = null; ecu.State = "necitit"; }
        int i = 0;
        foreach (var e in ecus)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(new ScanProgress(i++ * 100 / ecus.Count, $"Citesc coduri: {e.Display}…"));
            DtcReadResult res;
            try { res = await s.RunAsync(u => { u.Select(e.Address); return Read(u, includeInactive); }, ct); }
            catch (IOException ex) { res = new(new(), ex.Message, false); }
            if (res.Error != null)
            {
                e.DtcCount = null;
                e.State = "coduri: " + res.Error;
                ctx.Log(e.Display + " · " + res.Error);
                continue;
            }
            e.DtcCount = res.Codes.Count;
            e.State = res.ViaObd ? "OBD" : "OK";
            var ignored = res.Total - res.Codes.Count;
            ctx.Log($"  {e.Display}: {res.Codes.Count} coduri" +
                    (ignored > 0 ? $" ({ignored} ignorate: suportate dar fără defect)" : "") +
                    (res.ViaObd ? " · prin OBD" : "") +
                    (res.Total > 0 ? $" · răspuns: {res.Raw}{(res.Raw.Length >= 119 ? " …" : "")}" : ""));
            foreach (var d in res.Codes) ctx.Dtcs.Add(ToEntry(ctx, e, d, res.ViaObd));
        }
        var summary = $"{ctx.Dtcs.Count} coduri afișate · citire reușită pe {ecus.Count(e => e.DtcCount.HasValue)}/{ecus.Count} calculatoare";
        progress?.Report(new ScanProgress(100, summary));
        ctx.Log(summary);
    }

    /// <summary>UDS 14 FFFFFF, or OBD 04 if the ECU does not speak UDS.
    /// ECUs that want an extended session get one, then it is closed again.</summary>
    public static UdsResponse Clear(UdsClient uds)
    {
        var r = uds.ClearDtc();
        if (r.Positive) return r;
        if (r.Nrc is 0x7F or 0x11 or 0x22 or 0x33)
        {
            var open = uds.DiagnosticSession(3);
            if (open.Positive)
            {
                var again = uds.ClearDtc();
                uds.DiagnosticSession(1);
                if (again.Positive) return again;
                r = again;
            }
        }
        if (r.NoResponse || r.Nrc == 0x11)
        {
            var o = uds.Send(new byte[] { 0x04 }, 5000);
            if (o.Positive) return o;
        }
        return r;
    }

    public static string ClearHint(UdsResponse r) => r.Nrc switch
    {
        0x22 => " → pune contactul, motorul oprit, vehiculul staționar.",
        0x7F or 0x7E => " → calculatorul cere sesiune extinsă (10 03).",
        0x33 => " → calculatorul cere acces securizat (nivel 3).",
        _ => "",
    };

    /// <summary>19 04 — decodes F4xx (OBD) values; anything else needs OEM data, so the rest is shown raw.</summary>
    public static string ReadFreezeFrame(UdsClient uds, DtcEntry e)
    {
        if (e.ViaObd) return "Freeze frame OBD (mod 02) nu este încă implementat — folosește calculatorul în mod UDS.";
        var r = uds.ReadDtcSnapshot(e.Raw3);
        if (!r.Positive) return "Freeze frame indisponibil: " + r.Describe();
        var d = r.Raw;
        if (d.Length <= 6) return "Calculatorul nu are înregistrări freeze frame pentru acest cod.";
        var sb = new StringBuilder();
        int i = 6;
        while (i < d.Length)
        {
            int rec = d[i++];
            if (i >= d.Length) break;
            int n = d[i++];
            sb.AppendLine($"Înregistrarea #{rec} ({n} valori)");
            for (int k = 0; k < n; k++)
            {
                if (i + 2 > d.Length) return sb.ToString();
                int did = (d[i] << 8) | d[i + 1];
                i += 2;
                if ((did & 0xFF00) == 0xF400 && ObdPids.All.TryGetValue(did & 0xFF, out var p) && i + p.Bytes <= d.Length)
                {
                    var v = p.Decode(d[i..(i + p.Bytes)]);
                    sb.AppendLine($"   {p.Name}: {v:0.##} {p.Unit}");
                    i += p.Bytes;
                }
                else
                {
                    sb.AppendLine($"   DID 0x{did:X4}: lungimea nu e cunoscută fără date OEM.");
                    sb.AppendLine($"   Date brute rămase: {HexUtil.Of(d, i)}");
                    return sb.ToString();
                }
            }
        }
        return sb.ToString();
    }

    /// <summary>19 06 — format is OEM specific (counters, km…), shown raw.</summary>
    public static string ReadExtended(UdsClient uds, DtcEntry e)
    {
        if (e.ViaObd) return "Nu există date extinse în mod OBD.";
        var r = uds.ReadDtcExtended(e.Raw3);
        if (!r.Positive) return "Date extinse indisponibile: " + r.Describe();
        if (r.Raw.Length <= 6) return "Calculatorul nu are date extinse pentru acest cod.";
        return "Date extinse (format specific producătorului — decodare din fișierele OEM la nivelurile următoare):\n"
               + HexUtil.Of(r.Raw, 6);
    }
}
