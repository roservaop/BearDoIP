namespace BearDoIP.Modules;

/// <summary>Turns an OEM ECU short name (F197, e.g. "DMFL447") into a plain-language role.</summary>
public static class EcuRoles
{
    private static readonly Dictionary<string, string> Roles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["EIS"] = "Contact / imobilizator",
        ["EZS"] = "Contact / imobilizator",
        ["CPC"] = "Powertrain",
        ["ESP"] = "ESP / frânare",
        ["EBB"] = "Frână de parcare electrică",
        ["SCCM"] = "Coloană direcție",
        ["HU"] = "Head unit",
        ["HVAC"] = "Climatizare",
        ["ORC"] = "Airbag",
        ["DMFL"] = "Ușă față stânga",
        ["DMFR"] = "Ușă față dreapta",
        ["DMRL"] = "Ușă spate stânga",
        ["DMRR"] = "Ușă spate dreapta",
        ["ASBM"] = "Scaun",
        ["OHCM"] = "Consolă plafon",
        ["IBS"] = "Senzor baterie",
        ["VCS"] = "Comunicații vehicul",
        ["UDCM"] = "Modul uși",
        ["FSCM"] = "Frână de staționare",
        ["PARK"] = "Parcare",
        ["HERMES"] = "Modul comunicații",
        ["CBC"] = "Body controller",
        ["BC"] = "Body controller",
        ["SWSP"] = "Volan / comutatoare",
        ["MRD"] = "Radar",
        ["EPS"] = "Servodirecție",
        ["IC"] = "Cluster instrumente",
        ["RBM"] = "Modul baterie",
        ["SHM"] = "Modul scaun",
        ["KIN"] = "Modul cheie",
        ["FTS"] = "Senzor",
        ["SEAT"] = "Scaun",
        ["AASL"] = "Scaun (ajustare)",
        ["AAML"] = "Scaun (memorie)",
        ["RSS"] = "Suspensie",
        ["HLI"] = "Iluminare interioară",
        ["AIML"] = "Iluminare ambientală",
        ["CLT"] = "Capotă / portbagaj",
        ["TPM"] = "Presiune pneuri",
        ["ADC"] = "Asistență șofer",
        ["PCU"] = "Unitate putere",
        ["BMS"] = "Management baterie",
        ["DCDC"] = "Convertor DC/DC",
        ["CR"] = "Releu",
        ["MRG"] = "Modul relee",
        ["ZC"] = "Zonă confort",
        ["IDC"] = "Cuplare",
        ["DSM"] = "Modul scaun șofer",
        ["LIBB"] = "Modul baterie Li-ion",
        ["ONEBOX"] = "Frânare integrată",
        ["DRVU"] = "Unitate acționare",
        ["DCB"] = "Frână",
        ["GW"] = "Gateway",
        ["GATEWAY"] = "Gateway",
    };

    /// <summary>Role for an OEM short name, or null when unknown. "DMFL447" → "Ușă față stânga".</summary>
    public static string? Describe(string? systemName)
    {
        if (string.IsNullOrWhiteSpace(systemName)) return null;
        var letters = new string(systemName.TakeWhile(char.IsLetter).ToArray()).ToUpperInvariant();
        return letters.Length >= 3 && Roles.TryGetValue(letters, out var role) ? role : null;
    }
}
