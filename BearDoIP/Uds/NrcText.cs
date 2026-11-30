namespace BearDoIP.Uds;

/// <summary>ISO 14229-1 negative response codes, in Romanian.</summary>
public static class NrcText
{
    private static readonly Dictionary<int, string> Names = new()
    {
        [0x10] = "respingere generală",
        [0x11] = "serviciu nesuportat",
        [0x12] = "subfuncție nesuportată",
        [0x13] = "lungime/format mesaj incorect",
        [0x14] = "răspuns prea lung",
        [0x21] = "ocupat – repetă cererea",
        [0x22] = "condiții neîndeplinite (contact/motor/viteză)",
        [0x24] = "secvență de cereri greșită",
        [0x25] = "fără răspuns de la sub-componentă",
        [0x26] = "un defect împiedică execuția",
        [0x31] = "cerere în afara domeniului (DID/RID necunoscut)",
        [0x33] = "acces securizat refuzat",
        [0x35] = "cheie invalidă",
        [0x36] = "număr de încercări depășit",
        [0x37] = "timp de așteptare neexpirat",
        [0x70] = "upload/download neacceptat",
        [0x71] = "transfer suspendat",
        [0x72] = "eroare generală de programare",
        [0x73] = "contor bloc greșit",
        [0x78] = "răspuns în așteptare",
        [0x7E] = "subfuncție nesuportată în sesiunea activă",
        [0x7F] = "serviciu nesuportat în sesiunea activă",
        [0x81] = "turație prea mare",
        [0x82] = "turație prea mică",
        [0x83] = "motorul funcționează",
        [0x84] = "motorul nu funcționează",
        [0x85] = "timp de funcționare motor prea mic",
        [0x86] = "temperatură prea mare",
        [0x87] = "temperatură prea mică",
        [0x88] = "viteză prea mare",
        [0x89] = "viteză prea mică",
        [0x8A] = "pedală/clapetă prea sus",
        [0x8B] = "pedală/clapetă prea jos",
        [0x8C] = "transmisia nu e în neutru",
        [0x8D] = "transmisia nu e în treaptă",
        [0x8F] = "frâna nu e apăsată",
        [0x90] = "selectorul nu e în P",
        [0x91] = "ambreiaj convertizor blocat",
        [0x92] = "tensiune prea mare",
        [0x93] = "tensiune prea mică",
    };

    public static string Name(int nrc) => Names.TryGetValue(nrc, out var s) ? s : "cod necunoscut";
}
