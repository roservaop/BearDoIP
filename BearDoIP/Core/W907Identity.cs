namespace BearDoIP.Core;
public static class W907Identity
{
    // Restrict imported experimental W907 data to the VIN families observed.
    public static bool IsKnownVin(string? vin) =>
        vin != null && vin.Length == 17 &&
        vin.All(c => char.IsAsciiLetterOrDigit(c) && char.ToUpperInvariant(c) is not ('I' or 'O' or 'Q')) &&
        (vin.StartsWith("WDB907", StringComparison.OrdinalIgnoreCase) || vin.StartsWith("W1V3KDFZ", StringComparison.OrdinalIgnoreCase));
    public static bool Matches(byte[]? data, string? hex)
    {
        if (data is null || string.IsNullOrWhiteSpace(hex)) return false;
        try
        {
            var prefix = Convert.FromHexString(hex.Replace(" ", ""));
            return prefix.Length == 3 && data.Length >= 3 && data.Take(3).SequenceEqual(prefix);
        }
        catch (FormatException) { return false; }
    }
    public static string? ConfirmedName(int ecu, byte[]? data)
    {
        if (ecu == 0x07E007E8 && Matches(data, "00223F")) return "CDI – OM654 (MRD1)";
        if (ecu == 0x07E007E8 && Matches(data, "023203")) return "CDI – OM651";
        if (ecu == 0x07E407EC && Matches(data, "001D30")) return "SCR – AdBlue GEN4 (UDCM2)";
        if (ecu == 0x064105C1 && Matches(data, "00C80D")) return "IC907 – tablou de bord";
        return null;
    }
    public static string LegacyPrefix(int ecu) => ecu switch
    {
        0x07E007E8 => "00223F", 0x07E407EC => "001D30", 0x064105C1 => "00C80D", _ => ""
    };
}
