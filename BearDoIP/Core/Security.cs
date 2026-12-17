using BearDoIP.Uds;

namespace BearDoIP.Core;

/// <summary>
/// NIVEL 3 — the only place where secured access (UDS 0x27 seed/key, OEM tokens such as
/// Mercedes SFD) will ever be computed. The app ships with <see cref="NoSecurityProvider"/>:
/// secured steps are refused. A real provider is added only after an OEM data agreement
/// (Mercedes-Benz AG via B2B Connect, or a broker such as Bosch SDA) — there is no bypass.
/// </summary>
public interface ISecurityProvider
{
    string Name { get; }
    bool IsAuthorized { get; }

    /// <summary>Compute the key for a seed. Returns null if not allowed for this ECU/level.</summary>
    byte[]? ComputeKey(int ecuAddress, int level, byte[] seed);
}

public sealed class NoSecurityProvider : ISecurityProvider
{
    public string Name => "neconfigurat — nivelul 3 necesită autorizare OEM";
    public bool IsAuthorized => false;
    public byte[]? ComputeKey(int ecuAddress, int level, byte[] seed) => null;
}

public byte[]? ComputeKey(int ecuAddress, int level, byte[] seed) => null;
}

/// <summary>
/// Local provider: nivelul EZS 0x39 folosește Ed25519ph peste un seed de 32 de octeți (vezi
/// <see cref="SeedKey"/>). Seed-urile de altă lungime sunt refuzate explicit, nu cu o cheie greșită.
/// </summary>
public sealed class SeedKeyProvider : ISecurityProvider
{
    public string Name => "SeedKey Ed25519ph (EZS 0x39)";
    public bool IsAuthorized => true;

    public byte[]? ComputeKey(int ecuAddress, int level, byte[] seed)
    {
        if (seed.Length != 32) return null;
        var key = SeedKey.Compute(seed);
        return key.Length == 64 ? key : null;
    }
}

public static class SecurityService

public static class SecurityService
{
    /// <summary>Generic 0x27 handshake through an authorised provider.</summary>
    public static bool Unlock(UdsClient uds, ISecurityProvider provider, int ecu, int level, Action<string> log)
    {
        if (!provider.IsAuthorized)
        {
            log($"Acces securizat 0x27 (nivel {level}) indisponibil: {provider.Name}.");
            return false;
        }
        var r = uds.SecuritySeed(level);
        if (!r.Positive || r.Raw.Length < 2) { log("Seed: " + r.Describe()); return false; }
        var seed = r.Raw[2..];
        if (seed.All(b => b == 0)) { log("Calculatorul este deja deblocat."); return true; }
        var key = provider.ComputeKey(ecu, level, seed);
        if (key == null)
        {
            log($"„{provider.Name}”: fără algoritm pentru seed de {seed.Length} octeți la nivel 0x{level:X2}.");
            return false;
        }
        var k = uds.SecurityKey(level, key);
        log(k.Positive ? "Acces securizat acordat." : "Cheie: " + k.Describe());
        return k.Positive;
    }
}
