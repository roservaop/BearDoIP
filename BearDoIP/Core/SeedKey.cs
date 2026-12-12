namespace BearDoIP.Core;

/// <summary>SecurityAccess 27 39 / 27 3A pe EZS167 — Ed25519ph: seed 32 octeți, cheie 64 octeți.</summary>
public static class SeedKey
{
    public const string PrivateKeyHex = "E8D05A7F55C12BCC9FA323CD8548BBAEF8916A14535AA9CE9669815C9FE27007";
    public const string TestSeedHex = "8C9360E24EC169AC429602011E4DDE4F477060F6C4055423652D6B888B83CCE0";
    public const string TestKeyHex  = "CF1148393BB6AE889AB5FC5AC019861340611CBD5F5D705A6B94C852648537180D89FBBC05E7BB9E84B96987EBA119BC037CF1411D5A9B2A834BAC15B577E90F";

    /// <summary>Semnătură Ed25519ph peste seed-ul de 32 octeți. Întoarce 64 octeți sau gol.</summary>
    public static byte[] Compute(byte[] seed)
    {
        if (seed.Length != 32) return Array.Empty<byte>();
        var priv = Convert.FromHexString(PrivateKeyHex);
        var sig = new byte[64];
        Org.BouncyCastle.Math.EC.Rfc8032.Ed25519.SignPrehash(
            priv, 0, seed, new Org.BouncyCastle.Crypto.Digests.Sha512Digest(), sig, 0);
        return sig;
    }

    public static bool SelfTest()
        => Convert.ToHexString(Compute(Convert.FromHexString(TestSeedHex))) == TestKeyHex;
}
