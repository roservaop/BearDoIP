using BearDoIP.Core;
using BearDoIP.Transport;
using BearDoIP.Transport.J2534;
using BearDoIP.Uds;

namespace BearDoIP.Modules;

/// <summary>Finds the ECUs on the vehicle and reads their identification.</summary>
public static class EcuScanner
{
    /// <summary>Standard ISO 14229 identification DIDs (+ a few common OEM ones, hidden if unsupported).</summary>
    public static readonly (int Did, string Label)[] IdentDids =
    {
        (0xF197, "Nume sistem (F197)"),
        (0xF100, "Variantă diagnoză Mercedes (F100)"),
        (0xF190, "VIN (F190)"),
        (0xF187, "Număr piesă (F187)"),
        (0xF18A, "Furnizor (F18A)"),
        (0xF18C, "Număr de serie (F18C)"),
        (0xF18B, "Data fabricației (F18B)"),
        (0xF191, "Hardware (F191)"),
        (0xF192, "Hardware furnizor (F192)"),
        (0xF193, "Versiune hardware furnizor (F193)"),
        (0xF194, "Software furnizor (F194)"),
        (0xF195, "Versiune software furnizor (F195)"),
        (0xF189, "Versiune software (F189)"),
        (0xF19E, "Fișier date diagnoză (F19E)"),
        (0xF111, "OEM 0xF111"),
        (0xF121, "OEM 0xF121"),
        (0xF150, "OEM 0xF150"),
        (0xF151, "OEM 0xF151"),
    };

    public static List<EcuInfo> Scan(UdsClient uds, DiagSession s, VehicleProfile prof, EcuNameLibrary names,
        IProgress<ScanProgress> progress, CancellationToken ct, Action<string> log)
    {
        var found = new SortedSet<int>();
        var t = s.Transport;

        if (s.Kind == TransportKind.DoIP)
        {
            progress.Report(new ScanProgress(2, "DoIP: interogare funcțională…"));
            var f = t.DiscoverEcus(1500);
            if (f != null) foreach (var a in f) found.Add(a);

        }

        // CAN 11-bit with OEM id pairs (Mercedes…): raw-CAN TesterPresent sweep finds the real pairs.
        if (t is J2534Transport j && !prof.Is29 && prof.RawScanTo > prof.RawScanFrom)
        {
            var (pairs, orphans) = j.ScanCan11(prof.RawScanFrom, prof.RawScanTo, 40,
                (done, total) => progress.Report(new ScanProgress(2 + done * 60 / Math.Max(1, total),
                    $"Caut perechi CAN 0x{prof.RawScanFrom + done:X3}…   (găsite: {found.Count})")),
                ct);
            uds.ResetTarget();
            foreach (var pr in pairs)
            {
                ct.ThrowIfCancellationRequested();
                if (!uds.TrySelect(pr, log)) continue;
                if (UdsResponse.IsPresence(uds.TesterPresent(400).Raw)) found.Add(pr);
            }
            if (j.FunctionalIds.Count > 0)
                progress.Report(new ScanProgress(62, "Id-uri funcționale ignorate: " +
                    string.Join(", ", j.FunctionalIds.Select(x => $"0x{x:X3}"))));

            // Responders seen only on a functional id: try the usual physical request ids.
            foreach (var resp in orphans)
            {
                ct.ThrowIfCancellationRequested();
                foreach (var req in new[] { resp + 0x80, resp - 8, resp + 0x40, resp - 0x80 })
                {
                    if (req <= 0 || req > 0x7FF) continue;
                    var addr = (req << 16) | resp;
                    if (!uds.TrySelect(addr, log)) continue;
                    if (UdsResponse.IsPresence(uds.TesterPresent(200).Raw)) { found.Add(addr); break; }
                }
            }
            if (j.LastError.Length > 0 && pairs.Count == 0) progress.Report(new ScanProgress(72, j.LastError));
        }

        var routes = EcuRoutes.Load(prof.Id, s.Kind == TransportKind.D
