namespace BearDoIP.Transport;

/// <summary>
/// A transport that can carry one UDS request to one ECU and return its UDS response.
/// Implemented by <c>DoipTransport</c> (ISO 13400 / Ethernet) and <c>J2534Transport</c>
/// (CAN / ISO 15765 through a KTS 560 or any J2534 Pass-Thru device). The UDS bytes are
/// identical on both — only the envelope differs.
/// </summary>
public interface IUdsTransport : IDisposable
{
    /// <summary>Open the link (connect TCP + routing activation, or open the J2534 channel).</summary>
    bool Open();

    /// <summary>
    /// Select the ECU to talk to. For DoIP this is the logical address; for CAN it is the
    /// response address (the transport derives the matching request address).
    /// </summary>
    void SetTarget(int ecuAddress, bool is29bit = true);

    /// <summary>Send a UDS request and return the UDS response bytes (empty on timeout).</summary>
    byte[] Request(byte[] uds, int timeoutMs = 4000);
}
