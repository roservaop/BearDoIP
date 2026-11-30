namespace BearDoIP.Obd;

/// <summary>A standard SAE J1979 PID: also readable over UDS as DID 0xF4xx (ISO 27145).</summary>
public sealed record ObdPid(int Pid, string Name, string Unit, int Bytes, Func<byte[], double> Decode);

public static class ObdPids
{
    private static int A(byte[] d) => d.Length > 0 ? d[0] : 0;
    private static int AB(byte[] d) => d.Length > 1 ? (d[0] << 8) | d[1] : 0;

    public static readonly IReadOnlyDictionary<int, ObdPid> All = new Dictionary<int, ObdPid>
    {
        [0x04] = new(0x04, "Sarcină motor calculată", "%", 1, d => A(d) * 100.0 / 255),
        [0x05] = new(0x05, "Temperatură lichid răcire", "°C", 1, d => A(d) - 40),
        [0x06] = new(0x06, "Corecție amestec scurtă (B1)", "%", 1, d => (A(d) - 128) * 100.0 / 128),
        [0x07] = new(0x07, "Corecție amestec lungă (B1)", "%", 1, d => (A(d) - 128) * 100.0 / 128),
        [0x08] = new(0x08, "Corecție amestec scurtă (B2)", "%", 1, d => (A(d) - 128) * 100.0 / 128),
        [0x09] = new(0x09, "Corecție amestec lungă (B2)", "%", 1, d => (A(d) - 128) * 100.0 / 128),
        [0x0A] = new(0x0A, "Presiune combustibil", "kPa", 1, d => A(d) * 3.0),
        [0x0B] = new(0x0B, "Presiune galerie admisie (MAP)", "kPa", 1, d => A(d)),
        [0x0C] = new(0x0C, "Turație motor", "rpm", 2, d => AB(d) / 4.0),
        [0x0D] = new(0x0D, "Viteză vehicul", "km/h", 1, d => A(d)),
        [0x0E] = new(0x0E, "Avans aprindere", "°", 1, d => A(d) / 2.0 - 64),
        [0x0F] = new(0x0F, "Temperatură aer admisie", "°C", 1, d => A(d) - 40),
        [0x10] = new(0x10, "Debit aer (MAF)", "g/s", 2, d => AB(d) / 100.0),
        [0x11] = new(0x11, "Poziție clapetă", "%", 1, d => A(d) * 100.0 / 255),
        [0x1F] = new(0x1F, "Timp de la pornire", "s", 2, d => AB(d)),
        [0x21] = new(0x21, "Distanță cu martorul MIL aprins", "km", 2, d => AB(d)),
        [0x22] = new(0x22, "Presiune rampă (relativ la vacuum)", "kPa", 2, d => AB(d) * 0.079),
        [0x23] = new(0x23, "Presiune rampă combustibil", "kPa", 2, d => AB(d) * 10.0),
        [0x2C] = new(0x2C, "EGR comandat", "%", 1, d => A(d) * 100.0 / 255),
        [0x2D] = new(0x2D, "Eroare EGR", "%", 1, d => (A(d) - 128) * 100.0 / 128),
        [0x2F] = new(0x2F, "Nivel combustibil", "%", 1, d => A(d) * 100.0 / 255),
        [0x30] = new(0x30, "Porniri de la ștergerea codurilor", "", 1, d => A(d)),
        [0x31] = new(0x31, "Distanță de la ștergerea codurilor", "km", 2, d => AB(d)),
        [0x33] = new(0x33, "Presiune barometrică", "kPa", 1, d => A(d)),
        [0x3C] = new(0x3C, "Temperatură catalizator B1S1", "°C", 2, d => AB(d) / 10.0 - 40),
        [0x3E] = new(0x3E, "Temperatură catalizator B1S2", "°C", 2, d => AB(d) / 10.0 - 40),
        [0x42] = new(0x42, "Tensiune calculator", "V", 2, d => AB(d) / 1000.0),
        [0x43] = new(0x43, "Sarcină absolută", "%", 2, d => AB(d) * 100.0 / 255),
        [0x44] = new(0x44, "Lambda comandat", "λ", 2, d => AB(d) * 2.0 / 65536),
        [0x45] = new(0x45, "Poziție relativă clapetă", "%", 1, d => A(d) * 100.0 / 255),
        [0x46] = new(0x46, "Temperatură ambiantă", "°C", 1, d => A(d) - 40),
        [0x47] = new(0x47, "Poziție absolută clapetă B", "%", 1, d => A(d) * 100.0 / 255),
        [0x49] = new(0x49, "Poziție pedală accelerație D", "%", 1, d => A(d) * 100.0 / 255),
        [0x4A] = new(0x4A, "Poziție pedală accelerație E", "%", 1, d => A(d) * 100.0 / 255),
        [0x4C] = new(0x4C, "Clapetă comandată", "%", 1, d => A(d) * 100.0 / 255),
        [0x4D] = new(0x4D, "Timp cu martorul MIL aprins", "min", 2, d => AB(d)),
        [0x4E] = new(0x4E, "Timp de la ștergerea codurilor", "min", 2, d => AB(d)),
        [0x5A] = new(0x5A, "Poziție relativă pedală", "%", 1, d => A(d) * 100.0 / 255),
        [0x5B] = new(0x5B, "Viață rămasă baterie hibrid", "%", 1, d => A(d) * 100.0 / 255),
        [0x5C] = new(0x5C, "Temperatură ulei motor", "°C", 1, d => A(d) - 40),
        [0x5E] = new(0x5E, "Consum combustibil", "L/h", 2, d => AB(d) / 20.0),
        [0x61] = new(0x61, "Cuplu cerut de șofer", "%", 1, d => A(d) - 125),
        [0x62] = new(0x62, "Cuplu motor actual", "%", 1, d => A(d) - 125),
        [0x63] = new(0x63, "Cuplu de referință motor", "Nm", 2, d => AB(d)),
        [0xA6] = new(0xA6, "Kilometraj (odometru)", "km", 4,
            d => d.Length >= 4 ? (((long)d[0] << 24) | ((long)d[1] << 16) | ((long)d[2] << 8) | d[3]) / 10.0 : 0),
    };

    /// <summary>Decode a "supported PIDs" bitmap (PID 00/20/40/…): bit 7 of byte 0 = base+1.</summary>
    public static List<int> ParseSupported(int basePid, byte[] bitmap)
    {
        var res = new List<int>();
        for (int i = 0; i < 32 && i / 8 < bitmap.Length; i++)
            if ((bitmap[i / 8] & (0x80 >> (i % 8))) != 0) res.Add(basePid + i + 1);
        return res;
    }
}
