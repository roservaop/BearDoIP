namespace BearDoIP.Core;

// Reference: W177.184 A180 M282M, Xentry quick test and CAN captures 2026-12-07.
// No actuator instructions, no authorization data. Restrict to observed VIN family + live F100.
public static class W177Identity
{
    public static bool IsKnownVin(string? vin) =>
        vin != null && vin.Length == 17 &&
        vin.All(c => char.IsAsciiLetterOrDigit(c) && char.ToUpperInvariant(c) is not ('I' or 'O' or 'Q')) &&
        vin.StartsWith("W1K3G8EB", StringComparison.OrdinalIgnoreCase);
    private static readonly Dictionary<int,(string Variant,string Name)> Entries = new()
    {
        [0x580] = ("008510", "DMFL177 – ușă față stânga"),
        [0x582] = ("008510", "Modul ușă DM177 – poziție de confirmat"),
        [0x587] = ("00C028", "EZS – contact electronic"),
        [0x589] = ("001118", "SAM – modul caroserie"),
        [0x58B] = ("000A10", "HERMES – candidat (F100 neunic)"),
        [0x591] = ("001033", "HVAC – climatizare"),
        [0x59F] = ("00040A", "AML – iluminare ambientală"),
        [0x5AF] = ("000400", "LRE – electronică volan"),
        [0x5B7] = ("00800A", "TPAD – touchpad"),
        [0x5B8] = ("000287", "MBUX – HU7"),
        [0x5BB] = ("008601", "ZAN – grup display-uri"),
        [0x5BF] = ("000323", "MTAS-D – soclu telefon"),
        [0x5C1] = ("005C09", "IC177M – tablou de bord"),
        [0x5C5] = ("000103", "SRS – airbag"),
        [0x5D0] = ("008605", "PLI247 – far (poziție de confirmat)"),
        [0x5D2] = ("002003", "RDK – presiune pneuri"),
        [0x5D6] = ("008605", "PLI247 – far (poziție de confirmat)"),
        [0x5E6] = ("000509", "DDW – convertizor DC/DC 48 V"),
        [0x720] = ("008310", "MFK – cameră multifuncțională"),
        [0x722] = ("000313", "MBR – radar"),
        [0x723] = ("002149", "PARK – asistență parcare"),
        [0x725] = ("00B20E", "EPS – servodirecție"),
        [0x726] = ("002904", "MRM – modul coloană volan"),
        [0x7E8] = ("005907", "ME – M282M (MRG5)"),
        [0x7E9] = ("000270", "DKG – 7DCT300"),
        [0x7EA] = ("000E21", "ESP – stabilitate"),
        [0x7EB] = ("004509", "FSCU09 – pompă combustibil"),
        [0x7ED] = ("004B31", "PTCU – CPC3"),
        [0x7EE] = ("000710", "RSG – starter-generator 48 V"),
        [0x7EF] = ("00050A", "LIB48 – baterie 48 V"),
    };
    public static int Count => Entries.Count;
    public static string? ConfirmedName(string vin,int address,byte[]? f100)
    {
        return IsKnownVin(vin)?ReferenceName(address,f100):null;
    }
    public static string? ReferenceName(int address,byte[]? f100)
    {
        if(!Entries.TryGetValue(address & 0xFFFF,out var entry))return null;
        return W907Identity.Matches(f100,entry.Variant)?entry.Name:null;
    }
    private static readonly Dictionary<string,string> Codes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["U1106-88"] = "Magistrala LIN 6 are o disfuncționalitate. Magistrală OFF.",
        ["B2326-7B"] = "Senzor nivel lichid de spălare parbriz: nivel prea mic.",
        ["B1FBE-97"] = "Camera video 360° în hayon: funcționare limitată.",
        ["B2232-31"] = "PARKTRONIC: semnal inexistent.",
        ["U0122-86"] = "Comunicația cu calculatorul sistemului de tracțiune: semnal greșit.",
        ["U1188-87"] = "Comunicația cu soclul de telefon mobil al șoferului: mesaj lipsă.",
        ["P0531-00"] = "Senzorul de presiune al agentului frigorific are o disfuncționalitate.",
        ["B1640-2A"] = "Senzorul de temperatură al parbrizului: nu este prezentă o modificare a semnalului.",
    };
    public static string? Describe(string vin,string code,int ftb) =>
        IsKnownVin(vin) && ftb>=0 && Codes.TryGetValue($"{code}-{ftb:X2}",out var label)?label:null;
}
