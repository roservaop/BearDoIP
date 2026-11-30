using BearDoIP.Transport;

namespace BearDoIP.Uds;

public readonly record struct UdsResponse(byte[] Raw, bool Positive, int Nrc = -1)
{
    public int Sid => Raw.Length > 0 ? Raw[0] : -1;
    public string Hex() => string.Join(" ", Raw.Select(b => b.ToString("X2")));
}

/// <summary>UDS (ISO 14229) over any <see cref="IUdsTransport"/> — same service set as the Android app.</summary>
public sealed class UdsClient
{
    private readonly IUdsTransport _t;
    public UdsClient(IUdsTransport transport) => _t = transport;

    public void Select(int ecuAddress, bool is29 = true) => _t.SetTarget(ecuAddress, is29);

    private UdsResponse Send(byte[] req, int timeoutMs = 4000)
    {
        var d = _t.Request(req, timeoutMs);
        if (d.Length == 0) return new UdsResponse(d, false);
        if (d.Length >= 3 && d[0] == 0x7F) return new UdsResponse(d, false, d[2]);
        if (d[0] == 0x7F) return new UdsResponse(d, false);
        return new UdsResponse(d, true);
    }

    /// <summary>0x10 DiagnosticSessionControl (01=default, 03=extended).</summary>
    public UdsResponse DiagnosticSession(int sub) => Send(new byte[] { 0x10, (byte)sub });

    /// <summary>0x3E TesterPresent.</summary>
    public UdsResponse TesterPresent() => Send(new byte[] { 0x3E, 0x00 }, 1500);

    /// <summary>0x22 ReadDataByIdentifier.</summary>
    public UdsResponse ReadDid(int did) =>
        Send(new byte[] { 0x22, (byte)(did >> 8), (byte)did });

    /// <summary>0x19 02 reportDTCByStatusMask.</summary>
    public UdsResponse ReadDtc(int mask = 0xFF) =>
        Send(new byte[] { 0x19, 0x02, (byte)mask });

    /// <summary>0x14 ClearDiagnosticInformation. GATED: call only after explicit user confirm.</summary>
    public UdsResponse ClearDtc(int group = 0xFFFFFF) =>
        Send(new byte[] { 0x14, (byte)(group >> 16), (byte)(group >> 8), (byte)group });

    /// <summary>Read the VIN via 0x22 F190. Returns empty string if unavailable.</summary>
    public string ReadVin()
    {
        var r = ReadDid(0xF190);
        if (!r.Positive || r.Sid != 0x62) return "";
        var ascii = r.Raw.Skip(3).Where(b => b >= 0x20 && b <= 0x7E)
            .Select(b => (char)b).ToArray();
        return new string(ascii).Trim();
    }
}
