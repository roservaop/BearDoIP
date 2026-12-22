namespace BearDoIP.Core;

/// <summary>
/// Access levels. Every screen of the application belongs to one level; levels are implemented
/// one after another. The whole menu is visible from day one so the structure is final, but a
/// screen only works when its level is implemented (and, for level 3, authorised by the OEM).
/// </summary>
public enum AccessLevel
{
    /// <summary>Open diagnostics: read/clear DTC, live data, ident, service resets, report.</summary>
    Nivel1 = 1,
    /// <summary>Advanced service: actuator tests, adaptations/learning, calibrations.</summary>
    Nivel2 = 2,
    /// <summary>OEM-secured: coding/SCN, flashing, keys/immobiliser (certificates, SFD, SERMI).</summary>
    Nivel3 = 3,
}

public sealed record Feature(
    string Id,
    string Title,
    string Glyph,
    AccessLevel Level,
    bool Implemented,
    string Description,
    string[] Requirements);

public static class FeatureCatalog
{
    /// <summary>Highest level implemented in this build. Raise it when a level is finished.</summary>
    public const AccessLevel ImplementedLevel = AccessLevel.Nivel3;

    public static readonly IReadOnlyList<Feature> All = new[]
    {
        // ---------------- NIVEL 1 ----------------
        new Feature("vehicle", "Vehicul & calculatoare", "🚗", AccessLevel.Nivel1, true,
            "Identificare VIN, scanare calculatoare (topologie), identificare piese/software.",
            Array.Empty<string>()),
        new Feature("dtc", "Coduri de eroare", "⚠", AccessLevel.Nivel1, true,
            "Citire/ștergere coduri pe toate calculatoarele, status, tip defect, freeze frame.",
            Array.Empty<string>()),
        new Feature("live", "Valori reale", "📈", AccessLevel.Nivel1, true,
            "Parametri în timp real (OBD standard + DID-uri OEM din fișiere), grafic, înregistrare CSV.",
            Array.Empty<string>()),
        new Feature("service", "Resetări service", "🔄", AccessLevel.Nivel1, true,
            "Resetare interval service / ulei și alte proceduri de bază, rulate din fișiere validate.",
            Array.Empty<string>()),
        new Feature("report", "Raport", "🧾", AccessLevel.Nivel1, true,
            "Raport pentru client (HTML → PDF) și export CSV.",
            Array.Empty<string>()),
        new Feature("expert", "Consolă expert", "⌨", AccessLevel.Nivel1, true,
            "Cereri UDS manuale și trace complet — pentru dezvoltare și validarea procedurilor.",
            Array.Empty<string>()),
           new Feature("dids", "Explorator DID", "🔎", AccessLevel.Nivel1, true,
            "Enumeră identificatori de date pe un calculator, pe interval, și salvează răspunsurile. Descriere proprie când fișierele OEM lipsesc.",
            Array.Empty<string>()),
        new Feature("dids", "Explorator DID", "🔎", AccessLevel.Nivel1, true,
            "Enumeră identificatori de date pe un calculator, pe interval, și salvează răspunsurile. Descriere proprie când fișierele OEM lipsesc.",
            Array.Empty<string>()),
        new Feature("session", "Sesiune extinsă", "🔓", AccessLevel.Nivel1, true,
            "Deschide sesiune extinsă și acces securizat pe calculatorul ales, ține sesiunea vie și o închide la cerere.",
            Array.Empty<string>()),
        // ---------------- NIVEL 2 ----------------
        new Feature("actuators", "Teste actuatori", "🎛", AccessLevel.Nivel2, false,
            "Pornire/oprire componente (ventilatoare, pompe, electrovalve, relee) prin UDS 2F și 31.",
            new[]
            {
                "Definiții DID/RID per calculator (ODX/CBF, documentație OEM sau date proprii validate).",
                "Ecran dedicat cu control pornire/oprire și revenire automată (returnControlToECU).",
                "Interblocări de siguranță: motor oprit, viteză 0, frână de mână trasă.",
                "Motorul de proceduri există deja (folosit la resetări) — se reutilizează.",
            }),
        new Feature("adapt", "Adaptări & învățări", "🔧", AccessLevel.Nivel2, false,
            "Regenerare DPF, reînvățare clapetă/EGR, coduri injectoare, resetare adaptări cutie, înlocuire baterie.",
            new[]
            {
                "Proceduri cu pași condiționați și așteptare rezultat (routineResult) — deja în motor.",
                "Monitorizare valori reale în timpul procedurii (ex. temperatură DPF).",
                "Unele funcții cer acces securizat 0x27 → depind de nivelul 3 pe anumite mărci.",
            }),
        new Feature("calib", "Calibrări", "📐", AccessLevel.Nivel2, false,
            "Senzor unghi volan, nivel faruri, suspensie, calibrări ADAS (radar/cameră).",
            new[]
            {
                "Proceduri OEM per model + echipament de calibrare pentru ADAS.",
                "Deseori necesită 0x27 (nivel 3) pentru scriere.",
            }),

        // ---------------- NIVEL 3 ----------------
        new Feature("coding", "Codare / SCN", "🧩", AccessLevel.Nivel3, false,
            "Codare variantă, SCN online, activare/dezactivare funcții.",
            new[]
            {
                "Acord de utilizare a datelor cu Mercedes-Benz AG (B2B Connect) sau broker Bosch SDA.",
                "Certificate + token SFD pentru deblocarea calculatoarelor protejate.",
                "Implementare ISecurityProvider (seed/key 0x27 + SFD) — interfața există deja, neactivată.",
            }),
        new Feature("flash", "Programare calculatoare", "💾", AccessLevel.Nivel3, false,
            "Actualizare software / flash (UDS 34/36/37).",
            new[]
            {
                "Fișiere software originale + drepturi de distribuție de la OEM.",
                "Sursă de tensiune stabilizată și protecție la întreruperi.",
                "Acces securizat (nivel 3).",
            }),
        new Feature("keys", "Chei & imobilizator", "🔑", AccessLevel.Nivel3, false,
            "Învățare chei, înlocuire calculatoare antifurt.",
            new[]
            {
                "Acreditare SERMI (organism de evaluare CAB + înregistrare UMAS).",
                "Autentificare tehnician per operațiune, jurnal auditabil.",
            }),
    };

    public static string LevelTitle(AccessLevel l) => l switch
    {
        AccessLevel.Nivel1 => "NIVEL 1 · SERVICE DE BAZĂ",
        AccessLevel.Nivel2 => "NIVEL 2 · FUNCȚII AVANSATE",
        _ => "NIVEL 3 · SECURIZAT OEM",
    };
}
