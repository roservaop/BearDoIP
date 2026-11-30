namespace BearDoIP.Transport.J2534;

/// <summary>
/// CAN / ISO 15765 transport over a J2534 Pass-Thru device (KTS 560 etc.). The device does
/// ISO-TP segmentation itself, so one write + read exchanges a full UDS message.
/// </summary>
public sealed unsafe class J2534Transport : IUdsTransport
{
    private const uint ISO15765 = 6;
    private const uint CAN_29BIT_ID = 0x0100;
    private const uint ISO15765_FRAME_PAD = 0x40;
    private const uint FLOW_CONTROL_FILTER = 3;
    private const uint TX_MSG_TYPE = 0x01; // RxStatus bit: our own transmit echo

    private readonly J2534Native _n;
    private uint _dev, _chan;
    private bool _is29 = true;
    private int _reqId, _respId;
    private bool _connected;

    public J2534Transport(string dllPath) => _n = new J2534Native(dllPath);

    public bool Open()
    {
        if (_n.PassThruOpen(IntPtr.Zero, out _dev) != 0) return false;
        // 29-bit first (Mercedes); the caller can re-open 11-bit if needed.
        var flags = _is29 ? CAN_29BIT_ID : 0u;
        if (_n.PassThruConnect(_dev, ISO15765, flags, 500000, out _chan) != 0) return false;
        _connected = true;
        return true;
    }

    public void SetTarget(int ecuAddress, bool is29bit = true)
    {
        _is29 = is29bit;
        if (is29bit)
        {
            var sa = ecuAddress & 0xFF;
            _reqId = unchecked((int)(0x18DA00F1 | (uint)(sa << 8)));
            _respId = unchecked((int)(0x18DAF100 | (uint)sa));
        }
        else
        {
            _respId = ecuAddress;          // e.g. 0x7E8
            _reqId = ecuAddress - 8;        // e.g. 0x7E0
        }
        StartFlowControlFilter();
    }

    private void StartFlowControlFilter()
    {
        var txFlags = (_is29 ? CAN_29BIT_ID : 0u) | ISO15765_FRAME_PAD;

        PassThruMsg mask = new() { ProtocolID = ISO15765, TxFlags = txFlags, DataSize = 4 };
        PassThruMsg patt = new() { ProtocolID = ISO15765, TxFlags = txFlags, DataSize = 4 };
        PassThruMsg flow = new() { ProtocolID = ISO15765, TxFlags = txFlags, DataSize = 4 };

        PutId(mask.Data, unchecked((int)0xFFFFFFFF));
        PutId(patt.Data, _respId);
        PutId(flow.Data, _reqId);

        _n.PassThruStartMsgFilter(_chan, FLOW_CONTROL_FILTER, &mask, &patt, &flow, out _);
    }

    private static void PutId(byte* d, int id)
    {
        d[0] = (byte)(id >> 24); d[1] = (byte)(id >> 16);
        d[2] = (byte)(id >> 8); d[3] = (byte)id;
    }

    public byte[] Request(byte[] uds, int timeoutMs = 4000)
    {
        if (!_connected) return Array.Empty<byte>();
        var txFlags = (_is29 ? CAN_29BIT_ID : 0u) | ISO15765_FRAME_PAD;

        PassThruMsg tx = new() { ProtocolID = ISO15765, TxFlags = txFlags };
        PutId(tx.Data, _reqId);
        for (int i = 0; i < uds.Length; i++) tx.Data[4 + i] = uds[i];
        tx.DataSize = (uint)(4 + uds.Length);

        uint num = 1;
        if (_n.PassThruWriteMsgs(_chan, &tx, ref num, 200) != 0) return Array.Empty<byte>();

        var until = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < until)
        {
            PassThruMsg rx = new();
            uint rnum = 1;
            var rc = _n.PassThruReadMsgs(_chan, &rx, ref rnum, (uint)timeoutMs);
            if (rc != 0 || rnum == 0) continue;
            if ((rx.RxStatus & TX_MSG_TYPE) != 0) continue;   // our own transmit echo
            if (rx.DataSize <= 4) continue;                    // just the id (first-frame indication)

            int rid = (rx.Data[0] << 24) | (rx.Data[1] << 16) | (rx.Data[2] << 8) | rx.Data[3];
            if (rid != _respId) continue;

            int n = (int)rx.DataSize - 4;
            var outp = new byte[n];
            for (int i = 0; i < n; i++) outp[i] = rx.Data[4 + i];
            // response pending (0x7F .. 0x78): keep waiting for the real answer
            if (n >= 3 && outp[0] == 0x7F && outp[2] == 0x78) continue;
            return outp;
        }
        return Array.Empty<byte>();
    }

    public void Dispose()
    {
        try { if (_connected) _n.PassThruDisconnect(_chan); } catch { }
        try { _n.PassThruClose(_dev); } catch { }
        _n.Dispose();
    }
}
