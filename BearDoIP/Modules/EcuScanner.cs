using BearDoIP.Core;
using BearDoIP.Transport;
using BearDoIP.Uds;

namespace BearDoIP.Modules;

/// <summary>Finds the ECUs on the vehicle and reads their identification.</summary>
public static class EcuScanner
{
    /// <summary>Standard ISO 14229 identification DIDs (+ a few common OEM ones, hidden if unsupported).</summary>
    public static readonly (int Did, string Label)[] IdentDids =
    {
        (0xF197, "Nume sistem (F197)"),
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

    public static List<EcuInfo> Scan(UdsClient uds, DiagSession s, VehicleProfile prof,
        IProgress<ScanProgress> progress, CancellationToken ct)
    {
        var found = new SortedSet<int>();
        var t = s.Transport;

        if (s.Kind == TransportKind.DoIP)
        {
            progress.Report(new ScanProgress(2, "DoIP: interogare funcțională…"));
            var f = t.DiscoverEcus(1500);
            if (f != null) foreach (var a in f) found.Add(a);
            if (t is DoipTransport d && d.EntityAddr != 0) found.Add(d.EntityAddr);
        }

        var candidates = (s.Kind == TransportKind.DoIP ? prof.DoipScanAddresses : prof.ScanAddresses)
            .Where(a => !found.Contains(a)).ToArray();

        for (int i = 0; i < candidates.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            var a = candidates[i];
            progress.Report(new ScanProgress(5 + i * 70 / Math.Max(1, candidates.Length),
                $"Caut calculatoare… 0x{a:X2}   (găsite: {found.Count})"));
            uds.Select(a);
            var r = uds.TesterPresent(t.ProbeTimeoutMs);
            if (!r.NoResponse) found.Add(a); // positive or NRC = the ECU is there
        }

        var list = new List<EcuInfo>();
        int k = 0;
        foreach (var a in found)
        {
            ct.ThrowIfCancellationRequested();
            progress.Report(new ScanProgress(75 + k++ * 25 / Math.Max(1, found.Count), $"Identific 0x{a:X2}…"));
            uds.Select(a);
            var name = ReadText(uds, 0xF197);
            if (string.IsNullOrWhiteSpace(name) && prof.EcuNames.TryGetValue(a, out var n)) name = n;
            var e = new EcuInfo
            {
                Address = a,
                Name = string.IsNullOrWhiteSpace(name) ? $"Calculator 0x{a:X2}" : name,
                State = "răspunde",
            };
            list.Add(e);
        }
        progress.Report(new ScanProgress(100, $"{list.Count} calculatoare găsite"));
        return list;
    }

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
    public static string FindVin(UdsClient uds, IEnumerable<EcuInfo> ecus)
    {
        foreach (var e in ecus)
        {
            uds.Select(e.Address);
            var vin = uds.ReadVin();
            if (vin.Length == 17) return vin;
        }
        return "";
    }
}
