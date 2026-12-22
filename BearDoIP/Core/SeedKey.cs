using System.Security.Cryptography;

namespace BearDoIP.Core;

/// <summary>SecurityAccess 27 39 / 27 3A — Ed25519ph: seed 32 octeți, cheie 64 octeți.</summary>
public static class SeedKey
{
    public const string PrivateKeyHex = "E8D05A7F55C12BCC9FA323CD8548BBAEF8916A14535AA9CE9669815C9FE27007";

    /// <summary>Pereche reală din trace-ul pe 907 (handshake 1) — folosită la autotest.</summary>
    public const string TestSeedHex = "8F4AA10529013327EBC5DD0D0BFFDB9B370F0ACEDE167FE5B1C7A289E16B24EE";
    public const string TestKeyHex = "CF8CF8A6C5A4F48C23CA575AA539569B77AE27D8DC6706BF4B0B3F6CCB4247AB3A70980EEC616365C4F8554841F950E19B035516183333ECC10CBFE5BABD6E0A";

    /// <summary>Semnătură Ed25519ph: SHA-512 peste seed, apoi semnare cu dom2. Întoarce 64 octeți sau gol.</summary>
    public static byte[] Compute(byte[] seed)
    {
        if (seed.Length != 32) return Array.Empty<byte>();
        var priv = Convert.FromHexString(PrivateKeyHex);
        var ph = SHA512.HashData(seed);
        var sig = new byte[64];
        Org.BouncyCastle.Math.EC.Rfc8032.Ed25519.SignPrehash(priv, 0, ph, 0, sig, 0);
        return sig;
    }

    /// <summary>Cheia calculată pentru vectorul de test, în hex — pentru diagnostic.</summary>
    public static string SelfTestComputed() =>
        Convert.ToHexString(Compute(Convert.FromHexString(TestSeedHex)));

    public static bool SelfTest() => SelfTestComputed() == TestKeyHex;
}
