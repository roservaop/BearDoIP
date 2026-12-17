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

    /// <summary>Functional wake id used by the OEM tester (29-bit CAN) and the OBD broadcast (11-bit).</summary>
    public static int FunctionalWakeId(bool is29) => is29 ? 0x18DB33F1 : 0x7DF;

    public static List<EcuInfo> Scan(UdsClient uds, DiagSession s, VehicleProfile prof, EcuNameLibrary names,
        IProgress<ScanProgress> progress, CancellationToken ct, Action<string> log)
    {
        var found = new SortedSet<int>();
        var t = s.Transport;

        // The OEM tester does not address sleeping modules one by one: it broadcasts TesterPresent
        // functionally first, so every ECU wakes up, then probes. Without this only the few always-on
        // modules answer.
        Wake(s, prof, progress, ct, log);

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

        var routes = EcuRoutes.Load(prof.Id, s.Kind == TransportKind.DoIP, prof.Is29);
        var candidates = routes.Keys.Concat(s.Kind == TransportKind.DoIP ? prof.DoipScanAddresses : prof.ScanAddresses)
            .Concat(t is DoipTransport gateway ? new[] { gateway.EntityAddr } : Array.Empty<int>()).Distinct()
            .Where(a => !found.Contains(a) && !found.Any(f => f > 0xFFFF && (f & 0xFFFF) == a))
            .ToArray();

        for (int i = 0; i < candidates.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            var a = candidates[i];
            progress.Report(new ScanProgress(5 + i * 70 / Math.Max(1, candidates.Length),
                $"Caut calculatoare… 0x{a:X2}   (găsite: {found.Count})"));
            if (!uds.TrySelect(a, log)) continue;

            var r = uds.TesterPresent(Math.Max(t.ProbeTimeoutMs, 120));
            var present = UdsResponse.IsPresence(r.Raw);
            if (r.Nrc == 0x11)
            {
                // ECU care refuză 3E 00 în sesiunea implicită: încearcă sesiunea extinsă.
                var open = uds.DiagnosticSession(3);
                if (open.Positive) { present = true; uds.DiagnosticSession(1); }
            }
            if (present || (routes.ContainsKey(a) && uds.ReadDidData(0xF187, 650) is { Length: > 0 })) found.Add(a);
        }

        var list = new List<EcuInfo>();
        int k = 0;
        foreach (var a in found)
        {
            ct.ThrowIfCancellationRequested();
            progress.Report(new ScanProgress(75 + k++ * 25 / Math.Max(1, found.Count), $"Identific {AddrText(a)}…"));
            if (!uds.TrySelect(a, log))
            {
                list.Add(new EcuInfo { Address = a, Name = "Calculator " + AddrText(a), State = "Identificare incompletă" });
                continue;
            }
            // 1) name saved by the user / OEM file  2) ISO F197  3) OBD 09 0A (ECM, TCM…)  4) profile table
            var name = routes.GetValueOrDefault(a) ?? names.Lookup(prof.Brand, a) ?? "";
            bool explicitName = !string.IsNullOrWhiteSpace(name);
            string systemName = "";
            if (!explicitName)
            {
                var data = uds.ReadDidData(0xF197, 800) ?? Array.Empty<byte>();
                var length = Array.FindLastIndex(data, b => b is not (0 or 0xFF or 0x20)) + 1;
                if (length > 0 && data.Take(length).All(b => b is >= 0x20 and <= 0x7E))
                    name = systemName = System.Text.Encoding.ASCII.GetString(data, 0, length).Trim();
            }
            if (string.IsNullOrWhiteSpace(name)) name = EcuNameLibrary.ReadObdName(uds) ?? "";
            if (string.IsNullOrWhiteSpace(name) && prof.EcuNames.TryGetValue(a, out var n)) name = n;
            if (string.IsNullOrWhiteSpace(name) && s.Kind == TransportKind.J2534 && !prof.Is29 &&
                MercedesCanReference.Lookup(prof.Id, a) is string label)
                name = $"{label} (candidat din export CAN)";
            var part = ReadText(uds, 0xF111);
            if (string.IsNullOrWhiteSpace(part)) part = ReadText(uds, 0xF187);
            var e = new EcuInfo
            {
                Address = a,
                HasExplicitName = explicitName,
                SystemName = systemName,
                PartNumber = FormatPart(part, prof.Brand),
                Name = string.IsNullOrWhiteSpace(name) ? "Calculator " + AddrText(a) : name,
                State = "răspunde",
            };
            list.Add(e);
        }
        progress.Report(new ScanProgress(100, $"{list.Count} calculatoare găsite"));
        return list;
    }

    /// <summary>
    /// Broadcast TesterPresent three times with 120 ms spacing, exactly like the OEM tester does
    /// before it starts addressing modules. Leaves the raw channel open; the first Select closes it.
    /// </summary>
    private static void Wake(DiagSession s, VehicleProfile prof, IProgress<ScanProgress> progress,
        CancellationToken ct, Action<string> log)
    {
        if (s.Transport is not J2534Transport j) return;
        var fid = FunctionalWakeId(prof.Is29);
        progress.Report(new ScanProgress(1, $"Fază de wake: 3× 3E 00 funcțional pe 0x{fid:X}"));
        var frame = new byte[] { 0x02, 0x3E, 0x00 };
        for (int i = 0; i < 3; i++)
        {
            ct.ThrowIfCancellationRequested();
            try { j.SendRaw(fid, frame); }
            catch (Exception ex) { log($"Wake 0x{fid:X} eșuat: {ex.Message}"); return; }
            if (ct.WaitHandle.WaitOne(120)) ct.ThrowIfCancellationRequested();
        }
        log($"Wake trimis de 3 ori pe 0x{fid:X}, încep sondarea.");
    }

    /// <summary>Mercedes "2139005613" → "A 213 900 56 13"; anything else unchanged.</summary>
    public static string FormatPart(string raw, string brand)
    {
        var d = new string(raw.Where(char.IsDigit).ToArray());
        if (brand == "Mercedes-Benz" && d.Length == 10 && d.Length == raw.Trim().Length)
            return $"A {d[..3]} {d[3..6]} {d[6..8]} {d[8..10]}";
        return raw.Trim();
    }

    private static string AddrText(int a) => a > 0xFFFF ? $"0x{a >> 16:X3}/0x{a & 0xFFFF:X3}" : $"0x{a:X2}";

    public static string ReadText(UdsClient uds, int did, int timeoutMs = 800)
    {
        var d = uds.ReadDidData(did, timeoutMs);
        return d == null ? "" : HexUtil.TextOrHex(d);
    }

    public static List<KeyValuePair<string, string>> ReadIdent(UdsClient uds, int ecu)
    {
        uds.Select(ecu);
        var list = new List<KeyValuePair<string, string>>();
        foreach (var (did, label) in IdentDids)
        {
            var v = ReadText(uds, did);
            if (!string.IsNullOrWhiteSpace(v)) list.Add(new(label, v));
        }
        if (list.Count == 0) list.Add(new("Identificare", "Calculatorul nu a răspuns la DID-urile standard."));
        return list;
    }

    /// <summary>Ask the found ECUs for the VIN until one answers.</summary>
    public static string FindVin(UdsClient uds, IEnumerable<EcuInfo> ecus, Action<string> log)
    {
        foreach (var e in ecus)
        {
            if (!uds.TrySelect(e.Address, log)) continue;
            var vin = uds.ReadVin();
            if (vin.Length == 17) return vin;
        }
        return "";
    }
}
