namespace BearDoIP.Modules;

/// <summary>Exact D_RQ/D_RS suffix matches in the supplied KWP2000 export.
/// Used only as a reference after an 11-bit CAN pair has already responded.</summary>
internal static class MercedesCanReference
{
    private static readonly Dictionary<int, string> CanC = new()
    {
        [(0x78E << 16) | 0x78F] = "ART",
        [(0x784 << 16) | 0x785] = "BS",
        [(0x77A << 16) | 0x77B] = "CAS",
        [(0x702 << 16) | 0x4A0] = "DTR",
        [(0x79A << 16) | 0x79B] = "EHB",
        [(0x7B0 << 16) | 0x7B1] = "EHB2",
        [(0x788 << 16) | 0x789] = "EWM",
        [(0x78C << 16) | 0x78D] = "FS",
        [(0x778 << 16) | 0x779] = "FSCM",
        [(0x7E1 << 16) | 0x7E9] = "GS",
        [(0x6EA << 16) | 0x49D] = "ISM",
        [(0x796 << 16) | 0x797] = "KOMBI_C",
        [(0x794 << 16) | 0x795] = "LWR",
        [(0x7E0 << 16) | 0x7E8] = "MS",
        [(0x7B2 << 16) | 0x7B3] = "RGS_L",
        [(0x7B4 << 16) | 0x7B5] = "RGS_R",
        [(0x7A2 << 16) | 0x7A3] = "UP28",
    };

    private static readonly Dictionary<int, string> CanB = new()
    {
        [(0x4E0 << 16) | 0x5FF] = "EZS",
        [(0x5B4 << 16) | 0x4F4] = "KOMBI",
        [(0x6D5 << 16) | 0x4F5] = "MRM",
        [(0x6AF << 16) | 0x4EF] = "LRK",
        [(0x662 << 16) | 0x4E2] = "SAM_V",
        [(0x563 << 16) | 0x4E3] = "SAM_H",
        [(0x730 << 16) | 0x4F0] = "AAG",
        [(0x6C8 << 16) | 0x4E8] = "TVL",
        [(0x6CA << 16) | 0x4EA] = "TVR",
        [(0x749 << 16) | 0x4E9] = "THL",
        [(0x74B << 16) | 0x4EB] = "THR",
        [(0x577 << 16) | 0x4F7] = "HFS",
        [(0x667 << 16) | 0x4E7] = "DBE",
        [(0x6A5 << 16) | 0x4E5] = "OBF",
        [(0x6BC << 16) | 0x4FC] = "ARMADA",
        [(0x6A8 << 16) | 0x4C6] = "WSS",
        [(0x6AC << 16) | 0x4EC] = "SF",
        [(0x6AD << 16) | 0x4ED] = "SB",
        [(0x72E << 16) | 0x4EE] = "PFDS",
        [(0x6BE << 16) | 0x4FE] = "FDSVL",
        [(0x6BF << 16) | 0x4FF] = "FDSVR",
        [(0x57B << 16) | 0x4FB] = "SHZ",
        [(0x739 << 16) | 0x4F9] = "STH",
        [(0x791 << 16) | 0x4F1] = "KLA",
        [(0x726 << 16) | 0x4E6] = "MSS",
        [(0x733 << 16) | 0x4F3] = "PTS",
        [(0x5D6 << 16) | 0x4F6] = "AGW",
        [(0x640 << 16) | 0x680] = "MOST0",
        [(0x641 << 16) | 0x681] = "MOST1",
        [(0x642 << 16) | 0x682] = "MOST2",
        [(0x643 << 16) | 0x683] = "MOST3",
        [(0x644 << 16) | 0x684] = "MOST4",
        [(0x645 << 16) | 0x685] = "MOST5",
        [(0x646 << 16) | 0x686] = "MOST6",
        [(0x647 << 16) | 0x687] = "MOST7",
        [(0x648 << 16) | 0x688] = "MOST8",
        [(0x649 << 16) | 0x689] = "MOST9",
        [(0x64A << 16) | 0x68A] = "MOST10",
        [(0x64B << 16) | 0x68B] = "MOST11",
        [(0x64C << 16) | 0x68C] = "MOST12",
        [(0x64D << 16) | 0x68D] = "MOST13",
        [(0x64E << 16) | 0x68E] = "MOST14",
        [(0x64F << 16) | 0x68F] = "MOST15",
    };

    private static readonly Dictionary<int, string> Only211B = new()
    {
        [(0x661 << 16) | 0x4E1] = "SAM_B",
        [(0x560 << 16) | 0x4C0] = "RWT",
        [(0x561 << 16) | 0x4C1] = "ALB",
        [(0x6BD << 16) | 0x4FD] = "UBF",
        [(0x732 << 16) | 0x4F2] = "BSG",
        [(0x6B8 << 16) | 0x4F8] = "RDK",
    };

    private static readonly Dictionary<int, string> Only211C = new()
    {
        [(0x76A << 16) | 0x4AD] = "AFS_L",
        [(0x772 << 16) | 0x4AE] = "AFS_R",
    };

    private static readonly Dictionary<int, string> Only203B = new()
    {
        [(0x73D << 16) | 0x4FD] = "UBF",
        [(0x6B8 << 16) | 0x4F8] = "TPM",
        [(0x7DA << 16) | 0x4BB] = "ICANI",
        [(0x54A << 16) | 0x58A] = "NAVI",
        [(0x5DA << 16) | 0x4FA] = "TLM",
    };

    // The gateway can route multiple vehicle networks through one diagnostic connector.
    // The bus shown is provenance of the reference, not a measured channel.
    public static string? Lookup(string profileId, int pair)
    {
        bool is211 = profileId == BearDoIP.Core.VehicleProfile.Mercedes211219.Id;
        if (!is211 && profileId != BearDoIP.Core.VehicleProfile.Mercedes203209.Id) return null;
        var b = CanB.GetValueOrDefault(pair) ?? (is211 ? Only211B : Only203B).GetValueOrDefault(pair);
        var c = CanC.GetValueOrDefault(pair) ?? (is211 ? Only211C.GetValueOrDefault(pair) : null);
        if (b != null && c != null) return $"{b} [CAN B] / {c} [CAN C]";
        if (b != null) return $"{b} [CAN B]";
        return c != null ? $"{c} [CAN C]" : null;
    }
}
