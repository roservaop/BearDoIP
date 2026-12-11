namespace BearDoIP.Transport;

/// <summary>
/// A transport that can carry one UDS request to one ECU and return its UDS response.
/// Implemented by <c>DoipTransport</c> (ISO 13400 / Ethernet) and <c>J2534Transport</c>
/// (CAN / ISO 15765 through a KTS 560 or any J2534 Pass-Thru device). The UDS bytes are
/// identical on both — only the envelope differs. A future STM32H7 VCI only has to
/// implement this interface; everything above it (UDS, modules, UI) stays the same.
/// </summary>
public interface IUdsTransport : IDisposable
{
    /// <summary>Human readable name shown in the UI ("DoIP 169.254.100.1", "KTS 560").</summary>
    string Name { get; }

    /// <summary>Open the link (connect TCP + routing activation, or open the J2534 channel).</summary>
    bool Open();

    /// <summary>
    /// Select the ECU to talk to. For DoIP this is the logical address; for CAN 29-bit it is the
    /// ECU byte (18DAxxF1); for CAN 11-bit it is the response id (0x7E8 → request 0x7E0).
    /// </summary>
    void SetTarget(int ecuAddress, bool is29bit = true);

    /// <summary>Send a UDS request and return the UDS response bytes (empty on timeout/NACK).
    /// NRC 0x78 (response pending) is handled inside the transport.</summary>
    byte[] Request(byte[] uds, int timeoutMs = 3000);

    /// <summary>How long to wait for an ECU during a scan probe.</summary>
    int ProbeTimeoutMs => 150;

    /// <summary>Optional fast discovery (e.g. DoIP functional TesterPresent). Null = not supported.</summary>
    List<int>? DiscoverEcus(int timeoutMs) => null;

    /// <summary>Battery voltage measured by the adapter (J2534 READ_VBATT). Null = not available.</summary>
    double? ReadBatteryVoltage() => null;
    /// <summary>Trimite un cadru CAN brut (fără ISO-TP). Implicit: nesuportat.</summary>
    void SendRaw(int id, byte[] data) =>
        throw new NotSupportedException("Transportul nu suportă cadre CAN brute.");

    /// <summary>Ascultă un cadru pe un ID; callback-ul întoarce true când e cel așteptat.
    /// Implicit: nesuportat.</summary>
    bool ListenRaw(int id, Func<byte[], bool> onFrame, int timeoutMs) =>
        throw new NotSupportedException("Transportul nu suportă cadre CAN brute.");
     /// <summary>Ascultă orice cadru (fără filtru de ID) până la anulare sau inactivitate.</summary>
    int ListenAny(Action<int, byte[]> onFrame, int idleTimeoutMs, CancellationToken ct) =>
        throw new NotSupportedException("Transportul nu suportă cadre CAN brute.");}
