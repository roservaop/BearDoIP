using BearDoIP.Core;
using BearDoIP.Transport;
using BearDoIP.Transport.J2534;
using BearDoIP.Uds;

namespace BearDoIP.Modules;

/// <summary>
/// Broadcast wake before a scan. A professional tester does not address sleeping modules one by one:
/// it broadcasts TesterPresent functionally, then records who answers. Per transport: DoIP uses the
/// functional entity address and its discovery, CAN uses a raw broadcast frame.
/// </summary>
public static class EcuWake
{
    private const int ReplyBase = 0x18DAF100;   // 29-bit reply ids: 0x18DAF1 | (ECU << 8)

    /// <summary>Functional broadcast id per scheme. 0 = the scheme wakes itself another way.</summary>
    public static int FunctionalId(VehicleProfile p, TransportKind kind)
    {
        if (kind == TransportKind.DoIP) return 0xE400;      // DoIP functional entity address
        if (p.Is29) return 0x18DB33F1;                      // Mercedes 29-bit broadcast
        return p.RawScanTo > p.RawScanFrom ? 0 : 0x7DF;     // 11-bit: the raw sweep already wakes
    }

    /// <summary>Wakes the bus and returns every ECU address that answered the broadcast.</summary>
    public static List<int> Run(UdsClient uds, DiagSession s, VehicleProfile prof,
        IProgress<ScanProgress> progress, CancellationToken ct, Action<string> log)
    {
        var hits = new SortedSet<int>();
        var kind = s.Kind;

        // DoIP: the functional broadcast is the discovery itself.
        if (s.Transport is DoipTransport d)
        {
            progress.Report(new ScanProgress(1, $"DoIP: wake funcțional pe 0x{d.FunctionalAddr:X4}"));
            for (int i = 0; i < 3; i++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var r = d.DiscoverEcus(800);
                    if (r != null) foreach (var a in r) hits.Add(a);
                }
                catch (Exception ex) { log($"DoIP wake eșuat: {ex.Message}"); break; }
                if (ct.WaitHandle.WaitOne(120)) ct.ThrowIfCancellationRequested();
            }
            log($"DoIP wake: au răspuns {hits.Count} calculatoare.");
            return hits.ToList();
        }

        if (kind == TransportKind.J2534 && !prof.Is29 && prof.RawScanTo > prof.RawScanFrom)
        {
            log("Wake: la 11 biți sweep-ul brut trimite deja 3E 00 pe tot intervalul, nu dublez.");
            return hits.ToList();
        }

        var fid = FunctionalId(prof, kind);
        if (fid == 0) return hits.ToList();

        progress.Report(new ScanProgress(1, $"Fază de wake: 3× 3E 00 funcțional pe 0x{fid:X}"));
        for (int i = 0; i < 3; i++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (s.Transport is J2534Transport j)
                {
                    j.SendRaw(fid, new byte[] { 0x02, 0x3E, 0x00 });
                    j.ListenAny((id, dd) =>
                    {
                        if ((id & 0xFFFF0000) != ReplyBase) return;
                        var ecu = (id >> 8) & 0xFF;
                        if (dd.Length >= 2 && dd[0] == 0x02 && dd[1] == 0x7E) hits.Add(ecu);
                        else if (dd.Length >= 3 && dd[0] == 0x03 && dd[1] == 0x7F && dd[2] == 0x3E) hits.Add(ecu);
                    }, 120, ct);
                }
                else
                {
                    uds.TrySelect(fid, log);
                    uds.TesterPresent(300);
                }
            }
            catch (Exception ex) { log($"Wake 0x{fid:X} eșuat: {ex.Message}"); break; }
            if (ct.WaitHandle.WaitOne(120)) ct.ThrowIfCancellationRequested();
        }

        if (s.Transport is not J2534Transport) uds.ResetTarget();
        log($"Wake trimis de 3 ori pe 0x{fid:X}; au răspuns {hits.Count} calculatoare.");
        return hits.ToList();
    }
}
