namespace BearDoIP.Core;

/// <summary>How to address a family of vehicles: CAN id width, which addresses to scan, OBD ECU.</summary>
public sealed class VehicleProfile
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Brand { get; init; } = "*";
    public bool Is29 { get; init; }
    /// <summary>Seria de caroserie pentru care valabil profilul (ex. "214"); gol = toate.</summary>
    public string Series { get; init; } = "";

    /// <summary>CAN addresses to probe (29-bit: ECU byte; 11-bit: response id).</summary>
    public int[] ScanAddresses { get; init; } = Array.Empty<int>();

    /// <summary>DoIP logical addresses to probe physically (after functional discovery).
    /// Best effort until calibrated on real DoIP hardware.</summary>
    public int[] DoipScanAddresses { get; init; } = Array.Empty<int>();

    /// <summary>CAN 11-bit: request-id range scanned on a raw CAN channel to find OEM id pairs
    /// (0 = no raw scan, use <see cref="ScanAddresses"/> with the OBD "+8" convention).</summary>
    public int RawScanFrom { get; init; }
    public int RawScanTo { get; init; }

    /// <summary>Engine ECU for OBD/VIN on CAN.</summary>
    public int ObdEcu { get; init; }

    public string[] Wmi { get; init; } = Array.Empty<string>();

    /// <summary>Known names for addresses (filled from validated data; F197 is used first).</summary>
    public Dictionary<int, string> EcuNames { get; init; } = new();

    public override string ToString() => Name;

    /// <summary>Most Mercedes cars up to ~2020 (W205, W213, W222, W177…): OEM 11-bit id pairs behind the gateway.</summary>
    public static readonly VehicleProfile MercedesCan11 = new()
    {
        Id = "mb-can11",
        Name = "Mercedes-Benz · CAN 11-bit (W205/W213/W222…)",
        Brand = "Mercedes-Benz",
        Is29 = false,
        RawScanFrom = 0x400,
        RawScanTo = 0x7FF,
        ScanAddresses = Enumerable.Range(0x7E8, 8).ToArray(),
        DoipScanAddresses = Enumerable.Range(0x0001, 0xFF).ToArray(),
        ObdEcu = 0x7E8,
        Wmi = new[] { "WDB", "WDC", "WDD", "WDF", "W1K", "W1N", "W1V", "W1T", "WMX", "4JG", "55S" },
    };

    public static readonly VehicleProfile Mercedes211219 = new()
    {
        Id = "mb-211-219-can11",
        Name = "Mercedes-Benz · 211 / 219 · CAN 11-bit",
        Brand = "Mercedes-Benz",
        Is29 = false,
        RawScanFrom = MercedesCan11.RawScanFrom,
        RawScanTo = MercedesCan11.RawScanTo,
        ScanAddresses = MercedesCan11.ScanAddresses,
        ObdEcu = MercedesCan11.ObdEcu,
    };

    public static readonly VehicleProfile Mercedes203209 = new()
    {
        Id = "mb-203-209-can11",
        Name = "Mercedes-Benz · 203 / 209 · CAN 11-bit",
        Brand = "Mercedes-Benz",
        Is29 = false,
        RawScanFrom = MercedesCan11.RawScanFrom,
        RawScanTo = MercedesCan11.RawScanTo,
        ScanAddresses = MercedesCan11.ScanAddresses,
        ObdEcu = MercedesCan11.ObdEcu,
    };

    public static readonly VehicleProfile MercedesCan29 = new()
    {
        Id = "mb-can29",
        Name = "Mercedes-Benz · UDS CAN 29-bit",
        Brand = "Mercedes-Benz",
        Is29 = true,
        ScanAddresses = Enumerable.Range(0x00, 0x300).Where(a => a != 0xF1 && a != 0x33).ToArray(),
        DoipScanAddresses = Enumerable.Range(0x0001, 0xFF).ToArray(),
        ObdEcu = 0x10,
        Wmi = new[] { "WDB", "WDC", "WDD", "WDF", "W1K", "W1N", "W1V", "W1T", "WMX", "4JG", "55S" },
    };

    public static readonly VehicleProfile GenericCan11 = new()
    {
        Id = "generic-can11",
        Name = "Generic · OBD/UDS CAN 11-bit",
        Brand = "*",
        Is29 = false,
        RawScanFrom = 0x700,
        RawScanTo = 0x7FF,
        ScanAddresses = Enumerable.Range(0x7E8, 8).ToArray(),
        DoipScanAddresses = Enumerable.Range(0x0001, 0xFF).ToArray(),
        ObdEcu = 0x7E8,
    };

    public static readonly VehicleProfile GenericCan29 = new()
    {
        Id = "generic-can29",
        Name = "Generic · OBD/UDS CAN 29-bit",
        Brand = "*",
        Is29 = true,
        ScanAddresses = Enumerable.Range(0x00, 0x300).Where(a => a != 0xF1 && a != 0x33).ToArray(),
        DoipScanAddresses = Enumerable.Range(0x0001, 0xFF).ToArray(),
        ObdEcu = 0x10,
    };

    public static IReadOnlyList<VehicleProfile> All { get; } = new[] { MercedesCan11, Mercedes211219, Mercedes203209, MercedesCan29, GenericCan11, GenericCan29 };

    public static VehicleProfile? ByVin(string vin)
    {
        if (string.IsNullOrEmpty(vin) || vin.Length < 3) return null;
        var wmi = vin[..3].ToUpperInvariant();
        return All.FirstOrDefault(p => p.Wmi.Contains(wmi));
    }
}
