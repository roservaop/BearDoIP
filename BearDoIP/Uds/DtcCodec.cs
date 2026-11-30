namespace BearDoIP.Uds;

public readonly record struct Dtc(string Code, int Status);

/// <summary>Decodes UDS 19 02 responses into DTC codes, rejecting padding (same rules as the app).</summary>
public static class DtcCodec
{
    private static readonly char[] Letter = { 'P', 'C', 'B', 'U' };

    /// <summary>3-byte UDS DTC → "P0401" style string.</summary>
    public static string Decode3(int b0, int b1, int b2)
    {
        var l = Letter[(b0 >> 6) & 0x3];
        var d1 = (b0 >> 4) & 0x3;
        var d2 = b0 & 0xF;
        return $"{l}{d1}{d2:X}{b1:X2}";
    }

    private static bool IsPad(params int[] b) => b.All(x => x == 0x00) || b.All(x => x == 0xFF);

    /// <summary>Parse a "59 02 &lt;mask&gt; &lt;dtc3&gt;&lt;status&gt;…" payload.</summary>
    public static List<Dtc> ParseUds1902(byte[] data)
    {
        var outp = new List<Dtc>();
        if (data.Length < 4 || data[0] != 0x59 || data[1] != 0x02) return outp;
        var i = 3;
        while (i + 3 <= data.Length)
        {
            int d0 = data[i], d1 = data[i + 1], d2 = data[i + 2];
            int status = i + 3 < data.Length ? data[i + 3] : 0;
            if (!IsPad(d0, d1, d2) && !(d0 == 0 && d1 == 0))
                outp.Add(new Dtc(Decode3(d0, d1, d2), status));
            i += 4;
        }
        return outp.GroupBy(x => x.Code).Select(g => g.First()).ToList();
    }
}
