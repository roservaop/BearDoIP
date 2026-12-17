using BearDoIP.Core;
using BearDoIP.Transport;
using BearDoIP.Transport.J2534;
using BearDoIP.Uds;

namespace BearDoIP.Modules;

/// <summary>
/// Broadcast wake before a scan. A professional tester does not address sleeping modules one by one:
/// it broadcasts TesterPresent functionally so every ECU wakes, then probes. The broadcast id and the
/// transport depend on the addressing scheme, so this stays data driven and never throws.
/// </summary>
public static class EcuWake
{
    /// <summary>Functional broadcast id per scheme. 0 = the scheme wakes itself another way.</summary>
    public static int FunctionalId(VehicleProfile p, TransportKind kind)
    {
        if (kind == TransportKind.DoIP) return 0xE400;      // DoIP functional entity address
        if (p.Is29) return 0x18DB33F1;                      // Mercedes 29-bit broadcast
        return p.RawScanTo > p.RawScanFrom ? 0 : 0x7DF;     // 11-bit: the raw sweep already wakes
    }

    public static void Run(UdsClient uds, DiagSession s, VehicleProfile prof,
        IProgress<ScanProgress> progress, CancellationToken ct, Action<string> log)
    {
        var kind = s.Kind;
        if (kind == TransportKind.J2534 && !prof.Is29 && prof.RawScanTo > prof.RawScanFrom)
        {
            log("Wake: la 11 biți sweep-ul brut trimite deja 3E 00 pe tot intervalul, nu dublez.");
            return;
        }

        var fid = FunctionalId(prof, kind);
        if (fid == 0) return;

        progress.Report(new ScanProgress(1, $"Fază de wake: 3× 3E 00 funcțional pe 0x{fid:X}"));
        for (int i = 0; i < 3; i++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (s.Transport is J2534Transport j)
                {
                    j.SendRaw(fid, new byte[] { 0x02, 0x3E, 0x00 });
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
        log($"Wake trimis de 3 ori pe 0x{fid:X}, încep sondarea.");
    }
}
