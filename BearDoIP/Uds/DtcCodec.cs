namespace BearDoIP.Uds;

/// <summary>One DTC: 3 bytes (2 bytes SAE code + failure-type byte) and the ISO 14229 status byte.</summary>
public readonly record struct Dtc(int Raw3, int Status)
{
    public string Code => DtcCodec.Code(Raw3);
    public int Ftb => Raw3 & 0xFF;
    public string Full => $"{Code}-{Ftb:X2}";
}

/// <summary>Decodes UDS 19 02 and OBD 03/07 answers; rejects padding (no phantom codes).</summary>
public static class DtcCodec
{
    private static readonly char[] Letter = { 'P', 'C', 'B', 'U' };

    /// <summary>3-byte UDS DTC → "P0401" (the failure type byte is <see cref="Dtc.Ftb"/>).</summary>
    public static string Code(int raw3)
    {
        int b0 = (raw3 >> 16) & 0xFF, b1 = (raw3 >> 8) & 0xFF;
        var l = Letter[(b0 >> 6) & 0x3];
        var d1 = (b0 >> 4) & 0x3;
        var d2 = b0 & 0xF;
        return $"{l}{d1}{d2:X}{b1:X2}";
    }

    private static bool IsPad(int a, int b, int c) =>
        (a == 0 && b == 0 && c == 0) || (a == 0xFF && b == 0xFF && c == 0xFF);

    /// <summary>Parse "59 02 &lt;availMask&gt; [dtc3 status]…".</summary>
    public static bool IsUdsReport(byte[] d) => d.Length >= 3 && d[0] == 0x59 && d[1] == 2 && (d.Length - 3) % 4 == 0;

    public static List<Dtc> ParseUds(byte[] d)
    {
        var outp = new List<Dtc>();
        if (!IsUdsReport(d)) throw new FormatException("Răspuns DTC incomplet sau subfuncție incorectă.");
        for (int i = 3; i + 3 < d.Length; i += 4)
        {
            int a = d[i], b = d[i + 1], c = d[i + 2];
            int st = d[i + 3] & d[2];
            if (st == 0 || IsPad(a, b, c)) continue;
            outp.Add(new Dtc((a << 16) | (b << 8) | c, st));
        }
        return outp.GroupBy(x => x.Raw3).Select(g => g.First()).ToList();
    }

    /// <summary>Parse OBD mode 03/07 answer ("43 [n] AA BB …") → DTCs with a synthetic status.</summary>
    public static bool IsObdReport(byte[] d) => d.Length >= 2 && d[0] is 0x43 or 0x47 &&
        (d.Length % 2 == 1 || d[1] == (d.Length - 2) / 2);

    public static List<Dtc> ParseObd(byte[] d, int status)
    {
        var outp = new List<Dtc>();
        if (d.Length < 2) return outp;
        int start = 1;
        // CAN (ISO 15765-4) answers carry a count byte first.
        if ((d.Length - 2) % 2 == 0 && d[1] == (d.Length - 2) / 2) start = 2;
        for (int i = start; i + 1 < d.Length; i += 2)
        {
            int a = d[i], b = d[i + 1];
            if (a == 0 && b == 0) continue;
            outp.Add(new Dtc((a << 16) | (b << 8), status));
        }
        return outp.GroupBy(x => x.Raw3).Select(g => g.First()).ToList();
    }

    /// <summary>Real fault (active, pending, confirmed or failed since clear) vs. "supported but never failed".</summary>
    public static bool IsRelevant(int status) => (status & 0xAF) != 0;

    public static string StateText(int s)
    {
        var t = (s & 0x01) != 0 ? "Activ"
            : (s & 0x08) != 0 ? "Memorat"
            : (s & 0x04) != 0 ? "În așteptare"
            : (s & 0x02) != 0 ? "Defect în ciclul curent"
            : (s & 0x20) != 0 ? "Istoric"
            : "Inactiv";
        return (s & 0x80) != 0 ? t + " · martor" : t;
    }

    public static IEnumerable<string> StatusBits(int s)
    {
        string[] names =
        {
            "bit0 – defect prezent acum (testFailed)",
            "bit1 – defect în ciclul curent",
            "bit2 – în așteptare (pending)",
            "bit3 – confirmat / memorat",
            "bit4 – test necompletat de la ștergere",
            "bit5 – a apărut de la ultima ștergere",
            "bit6 – test necompletat în ciclul curent",
            "bit7 – cere aprinderea martorului (MIL)",
        };
        for (int i = 0; i < 8; i++)
            if ((s & (1 << i)) != 0) yield return names[i];
    }

    /// <summary>ISO 15031-6 / SAE J2012 failure type byte (the "-1C" part).</summary>
    public static string FtbText(int ftb) => Ftb.TryGetValue(ftb, out var s) ? s
        : ftb == 0 ? "fără sub-tip" : "sub-tip specific producătorului";

    private static readonly Dictionary<int, string> Ftb = new()
    {
        [0x01] = "defect electric general", [0x02] = "defect general de semnal",
        [0x03] = "defect semnal FM/PWM", [0x04] = "defect intern sistem",
        [0x05] = "defect programare sistem", [0x06] = "defect detectat de algoritm",
        [0x07] = "defect mecanic", [0x08] = "defect semnal/mesaj magistrală",
        [0x09] = "defect componentă",
        [0x11] = "scurtcircuit la masă", [0x12] = "scurtcircuit la plus (baterie)",
        [0x13] = "circuit întrerupt", [0x14] = "scurt la masă sau întrerupt",
        [0x15] = "scurt la plus sau întrerupt", [0x16] = "tensiune sub prag",
        [0x17] = "tensiune peste prag", [0x18] = "curent sub prag",
        [0x19] = "curent peste prag", [0x1A] = "rezistență sub prag",
        [0x1B] = "rezistență peste prag", [0x1C] = "tensiune în afara domeniului",
        [0x1D] = "curent în afara domeniului", [0x1E] = "rezistență în afara domeniului",
        [0x1F] = "circuit intermitent",
        [0x21] = "amplitudine semnal sub minim", [0x22] = "amplitudine semnal peste maxim",
        [0x23] = "semnal blocat jos", [0x24] = "semnal blocat sus",
        [0x25] = "formă de undă invalidă", [0x26] = "rată de variație prea mică",
        [0x27] = "rată de variație prea mare", [0x28] = "offset semnal în afara domeniului",
        [0x29] = "semnal invalid", [0x2F] = "semnal instabil (eratic)",
        [0x31] = "lipsă semnal",
        [0x41] = "eroare sumă de control", [0x42] = "eroare memorie",
        [0x43] = "eroare memorie specială", [0x44] = "eroare memorie date (RAM)",
        [0x45] = "eroare memorie program", [0x46] = "eroare memorie calibrare/parametri",
        [0x47] = "eroare watchdog / µC de siguranță", [0x48] = "eroare software de supraveghere",
        [0x49] = "defect electronic intern", [0x4A] = "componentă incorectă montată",
        [0x4B] = "supratemperatură",
        [0x51] = "neprogramat", [0x52] = "neactivat", [0x53] = "dezactivat",
        [0x54] = "lipsă calibrare", [0x55] = "neconfigurat",
        [0x56] = "configurație invalidă/incompatibilă", [0x57] = "software invalid/incompatibil",
        [0x61] = "eroare calcul semnal", [0x62] = "eroare comparare semnale",
        [0x63] = "timeout protecție circuit/componentă", [0x64] = "semnal neplauzibil",
        [0x65] = "prea puține tranziții", [0x66] = "prea multe tranziții",
        [0x67] = "semnal incorect după eveniment", [0x68] = "informație eveniment",
        [0x71] = "actuator blocat", [0x72] = "actuator blocat deschis",
        [0x73] = "actuator blocat închis", [0x74] = "actuator patinează",
        [0x75] = "poziția de avarie nu poate fi atinsă", [0x76] = "poziție de montaj greșită",
        [0x77] = "poziția comandată nu poate fi atinsă", [0x78] = "aliniere/reglaj incorect",
        [0x79] = "defect legătură mecanică", [0x7A] = "scurgere fluid / etanșare",
        [0x7B] = "nivel fluid scăzut",
        [0x81] = "date seriale invalide primite", [0x82] = "contor alive/secvență incorect",
        [0x83] = "sumă de protecție semnal incorectă", [0x84] = "semnal sub domeniul permis",
        [0x85] = "semnal peste domeniul permis", [0x86] = "semnal invalid (magistrală)",
        [0x87] = "mesaj lipsă (timeout comunicație)", [0x88] = "magistrală oprită (bus off)",
        [0x91] = "parametric", [0x92] = "performanță / funcționare incorectă",
        [0x93] = "nu funcționează", [0x94] = "funcționare neașteptată",
        [0x95] = "asamblare incorectă", [0x96] = "defect intern componentă",
        [0x97] = "funcționare blocată/obstrucționată", [0x98] = "supratemperatură componentă/sistem",
    };
}
