using System.Globalization;

namespace BearDoIP.Uds;

public static class HexUtil
{
    public static string Of(byte[] d, int start = 0) =>
        d.Length <= start ? "" : string.Join(" ", d.Skip(start).Select(b => b.ToString("X2")));

    /// <summary>"22 F1 90", "22F190", "0x22 0xF1 0x90" → bytes. Throws FormatException on bad input.</summary>
    public static byte[] Parse(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return Array.Empty<byte>();
        var t = s.Replace("0x", "").Replace("0X", "");
        var clean = new string(t.Where(c => !char.IsWhiteSpace(c) && c != ',' && c != '-').ToArray());
        if (clean.Any(c => !Uri.IsHexDigit(c))) throw new FormatException($"Caractere non-hex în „{s}”.");
        if (clean.Length % 2 != 0) throw new FormatException($"Număr impar de cifre hex în „{s}”.");
        var outp = new byte[clean.Length / 2];
        for (int i = 0; i < outp.Length; i++)
            outp[i] = byte.Parse(clean.AsSpan(2 * i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return outp;
    }

    /// <summary>"0x7E8" → hex, "2024" → decimal. Returns <paramref name="def"/> if empty/invalid.</summary>
    public static int ParseInt(string? s, int def = -1)
    {
        if (string.IsNullOrWhiteSpace(s)) return def;
        s = s.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return int.TryParse(s.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var h) ? h : def;
        return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : def;
    }

    /// <summary>ECU address: "0x10", "0x7E8" or a CAN 11-bit pair "0x7E0/0x7E8" (encoded req&lt;&lt;16 | resp).</summary>
    public static int ParseAddr(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return -1;
        var parts = s.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 2)
        {
            int req = ParseHexLoose(parts[0]), resp = ParseHexLoose(parts[1]);
            return req < 0 || resp < 0 ? -1 : (req << 16) | resp;
        }
        return ParseHexLoose(s);
    }

    private static int ParseHexLoose(string s)
    {
        s = s.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s[2..];
        return int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v) ? v : -1;
    }

    /// <summary>Printable ASCII if the bytes look like text, otherwise hex.</summary>
    public static string TextOrHex(byte[] d)
    {
        if (d.Length == 0) return "";
        var trimmed = d.AsEnumerable().Reverse().SkipWhile(b => b == 0x00 || b == 0xFF || b == 0x20).Reverse().ToArray();
        if (trimmed.Length > 0 && trimmed.All(b => b >= 0x20 && b <= 0x7E))
            return System.Text.Encoding.ASCII.GetString(trimmed).Trim();
        return Of(d);
    }
}
