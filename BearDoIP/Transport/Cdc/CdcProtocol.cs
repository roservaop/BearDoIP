namespace BearDoIP.Transport.Cdc;

/// <summary>BEAR-CDC/1 application protocol, independent of USB packet boundaries.</summary>
public static class CdcProtocol
{
    public const int MaxPayload = 4095;
    public const int MaxLine = 8300;
    public static (uint Tx, uint Rx) Target(int address, bool extended)
    {
        if (extended)
        {
            if (address < 0 || address > 255) throw new ArgumentOutOfRangeException(nameof(address));
            return (0x18DA00F1u | ((uint)address << 8), 0x18DAF100u | (uint)address);
        }
        int tx = address > 0xFFFF ? address >> 16 : address - 8;
        int rx = address > 0xFFFF ? address & 0xFFFF : address;
        if (tx < 0 || tx > 0x7FF || rx < 0 || rx > 0x7FF || tx == rx)
            throw new ArgumentOutOfRangeException(nameof(address));
        return ((uint)tx,(uint)rx);
    }
    // No protected access, writes, reset, actuator or programming in this first transport.
    public static bool IsReadOnly(byte[] p) => p.Length is > 0 and <= MaxPayload && (p[0] switch
    {
        0x01 or 0x09 => p.Length == 2,
        0x03 or 0x07 or 0x0A => p.Length == 1,
        0x19 => p.Length >= 2 && p[1] is 1 or 2 or 4 or 6,
        0x22 => p.Length >= 3 && p.Length % 2 == 1,
        0x3E => p.Length == 2 && p[1] == 0,
        _ => false
    });
    public static byte[] ParseRx(string body)
    {
        if (body == "TIMEOUT") return Array.Empty<byte>();
        if (!body.StartsWith("RX ", StringComparison.Ordinal)) throw new FormatException("CDC: " + body);
        var hex = body[3..];
        if (hex.Length < 2 || hex.Length > MaxPayload * 2 || (hex.Length & 1) != 0)
            throw new FormatException("CDC: invalid RX length");
        return Convert.FromHexString(hex);
    }
}
