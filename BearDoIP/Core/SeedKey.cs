using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace BearDoIP.Core;

/// <summary>SecurityAccess 27 39 / 27 3A — Ed25519ph: seed 32 octeți, cheie 64 octeți.</summary>
public static class SeedKey
{
    private const string PrivateKeyHex = "E8D05A7F55C12BCC9FA323CD8548BBAEF8916A14535AA9CE9669815C9FE27007";

    /// <summary>Pereche reală din trace-ul pe 907 (handshake 1) — folosită la autotest.</summary>
    public const string TestSeedHex = "8F4AA10529013327EBC5DD0D0BFFDB9B370F0ACEDE167FE5B1C7A289E16B24EE";
    public const string TestKeyHex = "CF8CF8A6C5A4F48C23CA575AA539569B77AE27D8DC6706BF4B0B3F6CCB4247AB3A70980EEC616365C4F8554841F950E19B035516183333ECC10CBFE5BABD6E0A";

    private static readonly BigInteger P = BigInteger.Pow(2, 255) - 19;
    private static readonly BigInteger L = BigInteger.Pow(2, 252) +
        BigInteger.Parse("27742317777372353535851937790883648493");
    private static readonly BigInteger D = Mod(-121665 * Inv(121666));
    private static readonly (BigInteger X, BigInteger Y) Base = (
        BigInteger.Parse("15112221349535400772501151409588531511454012693041857206046113283949847762202"),
        BigInteger.Parse("46316835694926478169428394003475163141307993866256225615783033603165251855960"));

    private static BigInteger Mod(BigInteger v) { var r = v % P; return r.Sign < 0 ? r + P : r; }
    private static BigInteger ModL(BigInteger v) { var r = v % L; return r.Sign < 0 ? r + L : r; }
    private static BigInteger Inv(BigInteger v) => BigInteger.ModPow(Mod(v), P - 2, P);
    private static BigInteger FromLe(byte[] b) => new(b, true, false);

    private static (BigInteger X, BigInteger Y) Add((BigInteger X, BigInteger Y) a, (BigInteger X, BigInteger Y) b)
    {
        var t = Mod(D * a.X % P * b.X % P * a.Y % P * b.Y);
        var x = Mod((a.X * b.Y + b.X * a.Y) % P * Inv(1 + t) % P);
        var y = Mod((a.Y * b.Y + a.X * b.X) % P * Inv(1 - t) % P);
        return (x, y);
    }

    private static (BigInteger X, BigInteger Y) Mul(BigInteger s, (BigInteger X, BigInteger Y) p)
    {
        var q = (X: BigInteger.Zero, Y: BigInteger.One);
        while (s > 0)
        {
            if (!s.IsEven) q = Add(q, p);
            p = Add(p, p);
            s >>= 1;
        }
        return q;
    }

    private static byte[] Encode((BigInteger X, BigInteger Y) p)
    {
        var v = p.Y | ((p.X & 1) << 255);
        var raw = v.ToByteArray(true, false);
        var outp = new byte[32];
        Array.Copy(raw, outp, Math.Min(32, raw.Length));
        return outp;
    }

    private static byte[] Dom()
    {
        var prefix = Encoding.ASCII.GetBytes("SigEd25519 no Ed25519 collisions");
        var dom = new byte[prefix.Length + 2];
        Array.Copy(prefix, dom, prefix.Length);
        dom[^2] = 1;
        dom[^1] = 0;
        return dom;
    }

    private static byte[] Join(params byte[][] parts)
    {
        var len = parts.Sum(p => p.Length);
        var outp = new byte[len];
        var off = 0;
        foreach (var p in parts) { Array.Copy(p, 0, outp, off, p.Length); off += p.Length; }
        return outp;
    }

    /// <summary>Semnătură Ed25519ph peste seed-ul de 32 octeți. Întoarce 64 octeți sau gol.</summary>
    public static byte[] Compute(byte[] seed)
    {
        if (seed.Length != 32) return Array.Empty<byte>();

        var h = SHA512.HashData(Convert.FromHexString(PrivateKeyHex));
        var a = FromLe(h[..32]);
        a &= (BigInteger.One << 254) - 8;
        a |= BigInteger.One << 254;
        var prefix = h[32..];
        var pub = Encode(Mul(a, Base));

        var dom = Dom();
        var ph = SHA512.HashData(seed);

        var r = ModL(FromLe(SHA512.HashData(Join(dom, prefix, ph))));
        var R = Encode(Mul(r, Base));
        var k = ModL(FromLe(SHA512.HashData(Join(dom, R, pub, ph))));
        var s = ModL(r + k * a);

        var sig = new byte[64];
        Array.Copy(R, sig, 32);
        var sb = s.ToByteArray(true, false);
        Array.Copy(sb, 0, sig, 32, Math.Min(32, sb.Length));
        return sig;
    }

    /// <summary>Cheia calculată pentru vectorul de test, în hex — pentru diagnostic.</summary>
    public static string SelfTestComputed() =>
        Convert.ToHexString(Compute(Convert.FromHexString(TestSeedHex)));

    public static bool SelfTest() => SelfTestComputed() == TestKeyHex;
}
