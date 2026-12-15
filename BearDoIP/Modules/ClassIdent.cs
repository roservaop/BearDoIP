using System.IO;
using BearDoIP.Core;
using BearDoIP.Uds;

namespace BearDoIP.Modules;

public enum IdentVerdict { Ok, Nrc, Unavailable, NoAnswer, Malformed }

public sealed class IdentRow
{
    public int Ecu { get; init; }
    public string Label { get; init; } = "";
    public string Request { get; init; } = "";
    public IdentVerdict Verdict { get; set; }
    public string Value { get; set; } = "";
    public string Detail { get; set; } = "";

    public string VerdictText => Verdict switch
    {
        IdentVerdict.Ok => "OK",
        IdentVerdict.Nrc => "RESPINS",
        IdentVerdict.Unavailable => "INDISPONIBIL",
        IdentVerdict.NoAnswer => "FARA RASPUNS",
        _ => "FORMAT GRESIT",
    };

    public string Line() =>
        $"0x{Ecu:X2}  {Request}  {VerdictText,-13} {Value}{(Detail.Length > 0 ? "  (" + Detail + ")" : "")}";
}

/// <summary>Blocul de identificare Xentry (01 00, 09 00, 09 0B, 01 01, 09 04, 09 02, 09 06, 01 03)
/// pe 18 DB 33 F1, cu decodor strict. Nivel 2 — numai cadre brute.</summary>
public static class IdentDecode
{
    public const int FunctionalId = 0x18DB33F1;

    public static readonly (byte Sid, byte Did, string Label)[] Jobs =
    {
        (0x01, 0x00, "Informatie diagnostică activă"),
        (0x09, 0x00, "Cod furnizor"),
        (0x09, 0x0B, "Identificare ECU"),
        (0x01, 0x01, "Informatie diagnostică activă 2"),
        (0x09, 0x04, "Număr de piesă"),
        (0x09, 0x02, "VIN"),
        (0x09, 0x06, "Fingerprint VSM"),
        (0x01, 0x03, "Contor de stare"),
    };

    public static byte[] Build(byte sid, byte did)
    {
        var f = new byte[8];
        f[0] = 0x02; f[1] = sid; f[2] = did;
        for (int i = 3; i < 8; i++) f[i] = 0x55;
        return f;
    }

    /// <summary>Răspunsurile vin pe 18 DA xx F1.</summary>
    public static bool IsResponseId(int id) => (id & 0xFFFF0000) == 0x18DA0000 && (id & 0xFF) == 0xF1;

    /// <summary>Id-ul pe care se trimite FlowControl către ECU-ul care a răspuns.</summary>
    public static int RequestIdFor(int responseId) => 0x18DAF100 | ((responseId >> 8) & 0xFF);

    public static IdentVerdict Decode(byte sid, byte did, byte[] payload, out string value, out string detail)
    {
        value = ""; detail = "";
        if (payload.Length == 0) return IdentVerdict.Malformed;

        if (payload[0] == 0x7F)
        {
            if (payload.Length < 3 || payload[1] != sid) { detail = "NRC fără ecou"; return IdentVerdict.Malformed; }
            var nrc = payload[2];
            detail = NrcText.Name(nrc);
            return nrc is 0x11 or 0x31 ? IdentVerdict.Unavailable : IdentVerdict.Nrc;
        }

        var plus = (byte)(sid + 0x40);
        int idx = payload[0] == plus ? 0 : payload.Length > 1 && payload[1] == plus ? 1 : -1;
        if (idx < 0) { detail = HexUtil.Of(payload); return IdentVerdict.Malformed; }
        if (payload.Length < idx + 2) { detail = "ecou DID lipsă"; return IdentVerdict.Malformed; }
        if (payload[idx + 1] != did) { detail = "DID diferit: " + HexUtil.Of(payload); return IdentVerdict.Malformed; }

        return Interpret(did, payload[(idx + 2)..], out value, out detail);
    }

    private static IdentVerdict Interpret(byte did, byte[] data, out string value, out string detail)
    {
        value = ""; detail = "";
        if (did is 0x02 or 0x04)
        {
            var txt = Ascii(data);
            var need = did == 0x02 ? 17 : 9;
            if (txt.Length < need) { value = txt; detail = $"{txt.Length} caractere, aștept {need}"; return IdentVerdict.Malformed; }
            value = txt;
            return IdentVerdict.Ok;
        }
        if (did == 0x06 && data.Length != 4)
        {
            value = HexUtil.Of(data); detail = $"{data.Length} octeți, aștept 4"; return IdentVerdict.Malformed;
        }
        if (data.Length == 0) { detail = "răspuns gol"; return IdentVerdict.Malformed; }
        value = HexUtil.Of(data);
        return IdentVerdict.Ok;
    }

    public static string Ascii(byte[] d) =>
        new(d.Where(b => b is >= (byte)'0' and <= (byte)'9' or >= (byte)'A' and <= (byte)'Z')
              .Select(b => (char)b).ToArray());
}

/// <summary>Rulează blocul de identificare. Cere transport J2534 (cadre brute).</summary>
public sealed class ClassIdentRunner
{
    private readonly DiagSession _s;
    private readonly Action<string> _log;
    private readonly Action<IdentRow> _onRow;
    private readonly Dictionary<int, byte[]> _done = new();
    private readonly Dictionary<int, (List<byte> Buf, int Total, int Expect, bool Bad)> _multi = new();

    public ClassIdentRunner(DiagSession s, Action<string> log, Action<IdentRow> onRow)
    {
        _s = s; _log = log; _onRow = onRow;
    }

    /// <summary>ECU care au răspuns măcar o dată.</summary>
    public SortedSet<int> Seen { get; } = new();

    public async Task RunAsync(CancellationToken ct)
    {
        for (int i = 0; i < IdentDecode.Jobs.Length; i++)
        {
            var (sid, did, label) = IdentDecode.Jobs[i];
            ct.ThrowIfCancellationRequested();
            _done.Clear(); _multi.Clear();

            var req = IdentDecode.Build(sid, did);
            await _s.RunAsync(u =>
            {
                if (!u.SendRawFrame(IdentDecode.FunctionalId, req))
                    throw new IOException(u.LastRawError);
            }, ct);

            _log($"{i + 1}/{IdentDecode.Jobs.Length}  {sid:X2} {did:X2} — {label}");

            var until = DateTime.UtcNow.AddMilliseconds(1500);
            while (DateTime.UtcNow < until) await CollectAsync(150, ct);

            foreach (var (ecu, payload) in _done)
            {
                var v = IdentDecode.Decode(sid, did, payload, out var value, out var detail);
                _onRow(new IdentRow { Ecu = ecu, Label = label, Request = $"{sid:X2} {did:X2}", Verdict = v, Value = value, Detail = detail });
            }

            await Task.Delay(100, ct);
        }
    }

    private async Task CollectAsync(int ms, CancellationToken ct)
    {
        try { await _s.RunAsync(u => u.MonitorRaw(OnFrame, ms, ct), ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { _log("colectare: " + ex.Message); }
    }

    private void OnFrame(int id, byte[] d)
    {
        if (d.Length == 0 || !IdentDecode.IsResponseId(id)) return;
        var ecu = (id >> 8) & 0xFF;
        Seen.Add(ecu);
        if (_done.ContainsKey(ecu)) return;

        var pci = d[0] >> 4;
        if (pci == 0)
        {
            var len = d[0] & 0x0F;
            if (len == 0 || len + 1 > d.Length) return;
            _done[ecu] = d[1..(1 + len)];
        }
        else if (pci == 1)
        {
            if (d.Length < 3) return;
            var total = ((d[0] & 0x0F) << 8) | d[1];
            if (total <= 2) return;
            var buf = new List<byte>(total);
            buf.AddRange(d[2..]);
            _multi[ecu] = (buf, total, 1, false);
            _ = _s.Uds.SendRawFrame(IdentDecode.RequestIdFor(id),
                new byte[] { 0x30, 0x08, 0x00, 0x55, 0x55, 0x55, 0x55, 0x55 });
        }
        else if (pci == 2 && _multi.TryGetValue(ecu, out var st))
        {
            if (st.Bad) return;
            if ((d[0] & 0x0F) != st.Expect) { _multi[ecu] = (st.Buf, st.Total, st.Expect, true); return; }
            st.Buf.AddRange(d[1..]);
            if (st.Buf.Count >= st.Total) _done[ecu] = st.Buf.Take(st.Total).ToArray();
            else _multi[ecu] = (st.Buf, st.Total, (st.Expect + 1) & 0x0F, false);
        }
    }
}
