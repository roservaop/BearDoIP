using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace BearDoIP.Core;

/// <summary>SecurityAccess 27 39 / 27 3A pe EZS167 — Ed25519ph: seed 32 octeti, cheie 64 octeti.</summary>
public static class SeedKey
{
    /// <summary>Cheie privata EZS167, nivel 0x39 (57).</summary>
    public const string PrivateKeyHex = "E8D05A7F55C12BCC9FA323CD8548BBAEF8916A14535AA9CE9669815C9FE27007";

    /// <summary>Pereche reala din trace-ul pe 907, acceptata de EZS cu 67 3A.</summary>
    public const string TestSeedHex = "8C9360E24EC169AC429602011E4DDE4F477060F6C4055423652D6B888B83CCE0";
    public const string TestKeyHex  = "CF1148393BB6AE889AB5FC5AC019861340611CBD5F5D705A6B94C852648537180D89FBBC05E7BB9E84B96987EBA119BC037CF1411D5A9B2A834BAC15B577E90F";

    /// <summary>Lungimi de cheie incercate pentru seed scurt, in ordine.</summary>
    public static readonly int[] ShortLengths = { 16, 64, 8 };

    private struct Pt
    {
        public BigInteger X;
        public BigInteger Y;
        public BigInteger Z;
        public BigInteger T;
    }

    private static readonly BigInteger P = BigInteger.Pow(2, 255) - 19;

    private static readonly BigInteger L = BigInteger.Pow(2, 252)
        + BigInteger.Parse("27742317777372353535851937790883648493");

    private static readonly BigInteger D2 = Mod(2 * Mod(-121665 * Inv(121666)));

    private static readonly BigInteger BX =
        BigInteger.Parse("15112221349535400772501151409588531511454012693041857206046113283949847762202");

    private static readonly BigInteger BY =
        BigInteger.Parse("46316835694926478169428394003475163141307993866256225615783033603165251855960");

    private static readonly Pt Base = Make(BX, BY, BigInteger.One, Mod(BX * BY));

    private static readonly byte[] Dom = BuildDom();

    private static Pt Make(BigInteger x, BigInteger y, BigInteger z, BigInteger t)
    {
        var r = new Pt();
        r.X = x;
        r.Y = y;
        r.Z = z;
        r.T = t;
        return r;
    }

    private static byte[] BuildDom()
    {
        var text = Encoding.ASCII.GetBytes("SigEd25519 no Ed25519 collisions");
        var res = new byte[text.Length + 2];
        Buffer.BlockCopy(text, 0, res, 0, text.Length);
        res[text.Length] = 1;
        res[text.Length + 1] = 0;
        return res;
    }

    private static BigInteger Mod(BigInteger v)
    {
        var r = v % P;
        return r.Sign < 0 ? r + P : r;
    }

    private static BigInteger Inv(BigInteger v)
    {
        return BigInteger.ModPow(Mod(v), P - 2, P);
    }

    private static BigInteger FromLe(byte[] b)
    {
        return new BigInteger(b, true, false);
    }

    private static byte[] ToLe32(BigInteger v)
    {
        var raw = v.ToByteArray(true, false);
        var res = new byte[32];
        for (var i = 0; i < raw.Length && i < 32; i++) res[i] = raw[i];
        return res;
    }

    private static Pt Add(Pt p, Pt q)
    {
        var a = Mod((p.Y - p.X) * (q.Y - q.X));
        var b = Mod((p.Y + p.X) * (q.Y + q.X));
        var c = Mod(p.T * D2 * q.T);
        var d = Mod(2 * p.Z * q.Z);
        var e = b - a;
        var f = d - c;
        var g = d + c;
        var h = b + a;

        var x3 = Mod(e * f);
        var y3 = Mod(g * h);
        var z3 = Mod(f * g);
        var t3 = Mod(e * h);
        return Make(x3, y3, z3, t3);
    }

    private static Pt Dbl(Pt p)
    {
        var a = Mod(p.X * p.X);
        var b = Mod(p.Y * p.Y);
        var c = Mod(2 * p.Z * p.Z);
        var d = Mod(-a);
        var sum = Mod(p.X + p.Y);
        var e = Mod(sum * sum - a - b);
        var g = Mod(d + b);
        var f = Mod(g - c);
        var h = Mod(d - b);

        var x3 = Mod(e * f);
        var y3 = Mod(g * h);
        var z3 = Mod(f * g);
        var t3 = Mod(e * h);
        return Make(x3, y3, z3, t3);
    }

    private static Pt Mul(BigInteger s, Pt p)
    {
        var q = Make(BigInteger.Zero, BigInteger.One, BigInteger.One, BigInteger.Zero);
        while (s.Sign > 0)
        {
            if (!s.IsEven) q = Add(q, p);
            p = Dbl(p);
            s >>= 1;
        }
        return q;
    }

    private static byte[] Encode(Pt p)
    {
        var z = Inv(p.Z);
        var x = Mod(p.X * z);
        var y = Mod(p.Y * z);
        var v = y | ((x & BigInteger.One) << 255);
        return ToLe32(v);
    }

    private static byte[] Concat(params byte[][] parts)
    {
        var total = 0;
        foreach (var part in parts) total += part.Length;

        var res = new byte[total];
        var offset = 0;
        foreach (var part in parts)
        {
            Buffer.BlockCopy(part, 0, res, offset, part.Length);
            offset += part.Length;
        }
        return res;
    }

    /// <summary>Semnatura Ed25519ph peste seed-ul primit de la ECU. Intoarce 64 octeti sau gol.</summary>
    public static byte[] Compute(byte[] seed)
    {
        if (seed.Length != 32) return Array.Empty<byte>();

        var priv = Convert.FromHexString(PrivateKeyHex);
        var h = SHA512.HashData(priv);

        var scalar = new byte[32];
        Buffer.BlockCopy(h, 0, scalar, 0, 32);
        scalar[0] &= 0xF8;
        scalar[31] &= 0x3F;
        scalar[31] |= 0x40;

        var a = FromLe(scalar);

        var prefix = new byte[32];
        Buffer.BlockCopy(h, 32, prefix, 0, 32);

        var pub = Encode(Mul(a, Base));

        var ph = SHA512.HashData(seed);

        var rInput = Concat(Dom, prefix, ph);
        var r = FromLe(SHA512.HashData(rInput)) % L;
        var bigR = Encode(Mul(r, Base));

        var kInput = Concat(Dom, bigR, pub, ph);
        var k = FromLe(SHA512.HashData(kInput)) % L;

        var s = (r + k * a) % L;

        var sig = new byte[64];
        Buffer.BlockCopy(bigR, 0, sig, 0, 32);
        Buffer.BlockCopy(ToLe32(s), 0, sig, 32, 32);
        return sig;
    }

    /// <summary>Umple un seed de 8 octeti la 32, dupa varianta de umplere.</summary>
    public static byte[] PadShort(byte[] seed8, int variant)
    {
        var msg = new byte[32];
        switch (variant)
        {
            case 0:
                seed8.CopyTo(msg, 0);
                break;
            case 1:
                for (var i = 0; i < 4; i++) seed8.CopyTo(msg, i * 8);
                break;
            default:
                Buffer.BlockCopy(SHA512.HashData(seed8), 0, msg, 0, 32);
                break;
        }
        return msg;
    }

    /// <summary>Cheie de lungimea ceruta dintr-un seed scurt (8 octeti), cu varianta de umplere data.</summary>
    public static byte[] ForLength(byte[] seed, int keyLen, int variant)
    {
        if (seed.Length == 32) return Compute(seed);
        if (seed.Length != 8) return Array.Empty<byte>();
        if (keyLen is not (8 or 16 or 64)) return Array.Empty<byte>();

        var sig = Compute(PadShort(seed, variant));
        if (sig.Length == 0) return Array.Empty<byte>();

        var key = new byte[keyLen];
        Buffer.BlockCopy(sig, 0, key, 0, keyLen);
        return key;
    }

    /// <summary>Cheie de 16 octeti pentru seed de 8 octeti (EZS cu seed scurt).</summary>
    public static byte[] ComputeShort(byte[] seed8, int variant = 0) => ForLength(seed8, 16, variant);

    /// <summary>Cheie de 64 octeti pentru seed de 8 octeti, cu umplere.</summary>
    public static byte[] ComputePadded(byte[] seed8, int variant) => ForLength(seed8, 64, variant);

    /// <summary>Calculeaza cheia dintr-un seed hex; intoarce hex majuscul sau gol.</summary>
    public static string ComputeHex(string seedHex)
    {
        try
        {
            var key = Compute(Convert.FromHexString(seedHex));
            return key.Length == 0 ? string.Empty : Convert.ToHexString(key);
        }
        catch (FormatException)
        {
            return string.Empty;
        }
    }

    /// <summary>Cheia calculata pentru vectorul de test, ca hex.</summary>
    public static string SelfTestComputed()
    {
        var got = Compute(Convert.FromHexString(TestSeedHex));
        return got.Length == 0 ? "(gol)" : Convert.ToHexString(got);
    }

    /// <summary>Verifica vectorul cunoscut.</summary>
    public static bool SelfTest()
    {
        var got = Compute(Convert.FromHexString(TestSeedHex));
        return Convert.ToHexString(got) == TestKeyHex;
    }
}
