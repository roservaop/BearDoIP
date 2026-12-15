using BearDoIP.Core;
using BearDoIP.Uds;

namespace BearDoIP.Modules;

public sealed class DtcRow
{
    public int Ecu { get; init; }
    public string Code { get; init; } = "";
    public byte Status { get; init; }
    public string Text => StatusText(Status);

    public static string StatusText(byte s)
    {
        var parts = new List<string>();
        if ((s & 0x01) != 0) parts.Add("defect activ");
        if ((s & 0x02) != 0) parts.Add("defect in ciclul curent");
        if ((s & 0x04) != 0) parts.Add("in asteptare");
        if ((s & 0x08) != 0) parts.Add("confirmat");
        if ((s & 0x10) != 0) parts.Add("test neincheiat de la stergere");
        if ((s & 0x20) != 0) parts.Add("a aparut de la stergere");
        if ((s & 0x40) != 0) parts.Add("test neincheiat in ciclul curent");
        if ((s & 0x80) != 0) parts.Add("martor aprins");
        return parts.Count == 0 ? "inactiv" : string.Join(", ", parts);
    }
}

/// <summary>Codificare DTC Mercedes: 3 octeți, litera (P/C/B/U) vine din ODX.
/// Câteva coduri cunoscute au litera fixată ca să iasă la fel ca în Xentry.</summary>
public static class DtcCodec2
{
    private static readonly Dictionary<string, char> Known = new()
    {
        ["1FCB97"] = 'B',
        ["25A664"] = 'B',
        ["112083"] = 'U',
        ["116000"] = 'U',
    };

    public static string Text(byte b0, byte b1, byte b2)
    {
        var hex = $"{b0:X2}{b1:X2}{b2:X2}";
        return Known.TryGetValue(hex, out var l) ? l + hex : hex;
    }

    public static List<(string Code, byte Status)> Parse(byte[] payload)
    {
        var list = new List<(string, byte)>();
        if (payload.Length < 2 || payload[0] != 0x59) return list;
        for (int i = 2; i + 3 < payload.Length; i += 4)
        {
            if (payload[i] == 0 && payload[i + 1] == 0 && payload[i + 2] == 0) break;
            list.Add((Text(payload[i], payload[i + 1], payload[i + 2]), payload[i + 3]));
        }
        return list;
    }
}

/// <summary>Citește DTC-urile pe fiecare ECU găsit. Dacă serviciul cere sesiune extinsă,
/// o deschide, reîncearcă o dată și revine la sesiunea implicită.</summary>
public static class ClassDtcReader
{
    public static async Task RunAsync(DiagSession s, IReadOnlyList<int> ecus, Action<string> log,
        Action<DtcRow> onRow, CancellationToken ct)
    {
        foreach (var ecu in ecus)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var (rows, note) = await s.RunAsync(u =>
                {
                    u.Select(ecu);
                    var r = u.ReadDtcByStatus();
                    var opened = false;
                    if (!r.Positive && r.Nrc is 0x7F or 0x11 or 0x22)
                    {
                        u.DiagnosticSession(3);
                        Thread.Sleep(80);
                        opened = true;
                        r = u.ReadDtcByStatus();
                    }
                    var list = r.Positive ? DtcCodec2.Parse(r.Raw) : new List<(string, byte)>();
                    var text = r.Positive ? "" : r.Describe();
                    if (opened) u.DiagnosticSession(1);
                    return (list, text);
                }, ct);

                foreach (var (code, status) in rows) onRow(new DtcRow { Ecu = ecu, Code = code, Status = status });
                log($"0x{ecu:X2}: {rows.Count} defecte{(note.Length > 0 ? " — " + note : "")}");
            }
            catch (Exception ex) { log($"0x{ecu:X2}: {ex.Message}"); }
            await Task.Delay(80, ct);
        }
    }
}
