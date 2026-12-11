namespace BearDoIP.Transport.J2534;

/// <summary>
/// CAN / ISO 15765 transport over a J2534 Pass-Thru device (KTS 560 etc.). The device does
/// ISO-TP segmentation itself, so one write + read exchanges a full UDS message.
/// The CAN id width (11/29-bit) is fixed when the channel is opened (vehicle profile).
/// </summary>
public sealed unsafe class J2534Transport : IUdsTransport
{
    private const uint CAN = 5;
    private const uint ISO15765 = 6;
    private const uint PASS_FILTER = 1;
    private const uint CAN_29BIT_ID = 0x0100;
    private const uint ISO15765_FRAME_PAD = 0x40;
    private const uint FLOW_CONTROL_FILTER = 3;
    private const uint TX_MSG_TYPE = 0x01;      // RxStatus bit: our own transmit echo
    private const uint READ_VBATT = 0x03;
    private const uint CLEAR_RX_BUFFER = 0x08;

    private readonly J2534Native _n;
    private readonly string _name;
    private readonly bool _is29;
    private uint _dev, _chan, _filterId;
    private bool _opened, _connected, _hasFilter;
    private int _reqId, _respId;
    private uint _rawChan;
    private bool _rawOpen;

    public string Name => _name;
    public string LastError { get; private set; } = "";
    public int ProbeTimeoutMs => 150;

    public J2534Transport(string dllPath, string name, bool is29)
    {
        _n = new J2534Native(dllPath);
        _name = name;
        _is29 = is29;
    }

    public bool Open()
    {
        var rc = _n.PassThruOpen(IntPtr.Zero, out _dev);
        if (rc != 0) { LastError = $"PassThruOpen: {ErrorText(rc)}"; return false; }
        _opened = true;
        return ConnectIso();
    }

    private bool ConnectIso()
    {
        var rc = _n.PassThruConnect(_dev, ISO15765, _is29 ? CAN_29BIT_ID : 0u, 500000, out _chan);
        if (rc != 0) { LastError = $"PassThruConnect ISO15765: {ErrorText(rc)}"; return false; }
        _connected = true;
        _hasFilter = false;
        return true;
    }

    /// <summary>J2534-1 04.04 status codes in plain words.</summary>
    public static string ErrorText(int rc) => rc switch
    {
        0x01 => "funcție nesuportată de driver (cod 1)",
        0x02 => "canal invalid (cod 2)",
        0x03 => "protocol nesuportat (cod 3)",
        0x06 => "flaguri invalide (cod 6)",
        0x07 => "eroare nespecificată a driverului (cod 7)",
        0x08 => "adaptorul nu este conectat / nu e configurat în DDC (cod 8)",
        0x09 => "timeout (cod 9)",
        0x0C => "limită depășită — prea multe filtre/canale (cod 12)",
        0x0E => "adaptorul e folosit de alt program (ESI, Xentry, DDC) (cod 14)",
        0x10 => "buffer gol (cod 16)",
        0x14 => "canal deja folosit — pinii sunt ocupați de alt canal (cod 20)",
        0x17 => "lipsește filtrul de flow control (cod 23)",
        0x19 => "viteză CAN invalidă (cod 25)",
        _ => $"cod {rc}",
    };

    public void SetTarget(int ecuAddress, bool is29bit = true)
    {
        if (_rawOpen) LeaveRaw();
        if (_is29)
        {
            var sa = ecuAddress & 0xFF;
            _reqId = unchecked((int)(0x18DA00F1 | (uint)(sa << 8)));
            _respId = unchecked((int)(0x18DAF100 | (uint)sa));
        }
        else if (ecuAddress > 0xFFFF)
        {
            _reqId = ecuAddress >> 16;     // pair found by ScanCan11 (OEM ids, e.g. Mercedes)
            _respId = ecuAddress & 0xFFFF;
        }
        else
        {
            _respId = ecuAddress;          // e.g. 0x7E8
            _reqId = ecuAddress - 8;       // e.g. 0x7E0 (OBD convention)
        }
        if (!_connected) throw new IOException("Canalul ISO15765 este închis.");
        // Most devices allow only ~10 filters: always remove the previous one before adding.
        if (_hasFilter)
        {
            _n.PassThruStopMsgFilter(_chan, _filterId);
            _hasFilter = false;
        }
        StartFlowControlFilter();
        _n.PassThruIoctl(_chan, CLEAR_RX_BUFFER, IntPtr.Zero, IntPtr.Zero);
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

        var rc = _n.PassThruStartMsgFilter(_chan, FLOW_CONTROL_FILTER, &mask, &patt, &flow, out _filterId);
        _hasFilter = rc == 0;
        if (rc != 0) throw new IOException(LastError = $"PassThruStartMsgFilter: {ErrorText(rc)}");
    }

    private static void PutId(byte* d, int id)
    {
        d[0] = (byte)(id >> 24); d[1] = (byte)(id >> 16);
        d[2] = (byte)(id >> 8); d[3] = (byte)id;
    }

    public byte[] Request(byte[] uds, int timeoutMs = 3000)
    {
        if (_rawOpen) LeaveRaw();
        if (!_connected || uds.Length == 0 || uds.Length > 4000) return Array.Empty<byte>();
        var txFlags = (_is29 ? CAN_29BIT_ID : 0u) | ISO15765_FRAME_PAD;

        PassThruMsg tx = new() { ProtocolID = ISO15765, TxFlags = txFlags };
        PutId(tx.Data, _reqId);
        for (int i = 0; i < uds.Length; i++) tx.Data[4 + i] = uds[i];
        tx.DataSize = (uint)(4 + uds.Length);

        uint num = 1;
        var write = _n.PassThruWriteMsgs(_chan, &tx, ref num, 500);
        if (write != 0 || num != 1) throw new IOException($"PassThruWriteMsgs: {ErrorText(write)} ({num} mesaje)");

        var until = Environment.TickCount64 + timeoutMs;
        var pendingLimit = until + 30000;
        while (true)
        {
            var left = until - Environment.TickCount64;
            if (left <= 0) return Array.Empty<byte>();

            PassThruMsg rx = new();
            uint rnum = 1;
            var read = _n.PassThruReadMsgs(_chan, &rx, ref rnum, (uint)Math.Min(left, 100));
            if (read is 0x09 or 0x10) continue;
            if (read != 0) throw new IOException($"PassThruReadMsgs: {ErrorText(read)}");
            if (rnum == 0) continue;
            if ((rx.RxStatus & TX_MSG_TYPE) != 0) continue;   // our own transmit echo
            if (rx.ProtocolID != ISO15765 || rx.DataSize is <= 4 or > 4128 || (rx.RxStatus & 0x0A) != 0) continue;                    // first-frame / tx indications

            int rid = (rx.Data[0] << 24) | (rx.Data[1] << 16) | (rx.Data[2] << 8) | rx.Data[3];
            if (rid != _respId) continue;

            int n = (int)rx.DataSize - 4;
            var outp = new byte[n];
            for (int i = 0; i < n; i++) outp[i] = rx.Data[4 + i];
            if (!BearDoIP.Uds.UdsResponse.Matches(uds[0], outp)) continue;
            if (n == 3 && outp[0] == 0x7F && outp[2] == 0x78)
            {
                until = Math.Min(pendingLimit, Environment.TickCount64 + 5000); // response pending → P2* timing
                continue;
            }
            return outp;
        }
    }

    /// <summary>
    /// Finds CAN 11-bit diagnostic id pairs the way OEM testers do: temporarily switch to a raw CAN
    /// channel, send a single-frame TesterPresent (02 3E 00) on every request id in the range and
    /// record which id answers with 7E 00 / 7F 3E. Afterwards the ISO 15765 channel is re-opened.
    /// Returns encoded addresses (req &lt;&lt; 16 | resp).
    /// </summary>
    public (List<int> Pairs, List<int> Orphans) ScanCan11(int fromId, int toId, int waitMs, Action<int, int>? progress, CancellationToken ct)
    {
        // request id → response ids that answered it
        var seen = new Dictionary<int, HashSet<int>>();
        if (!_opened || _is29) return (new List<int>(), new List<int>());

        if (_hasFilter) { _n.PassThruStopMsgFilter(_chan, _filterId); _hasFilter = false; }
        if (_connected) { _n.PassThruDisconnect(_chan); _connected = false; }

        uint ch;
        var rc = _n.PassThruConnect(_dev, CAN, 0u, 500000, out ch);
        if (rc != 0)
        {
            LastError = "Canal CAN brut: " + ErrorText(rc);
            ConnectIso();
            return (new List<int>(), new List<int>());
        }
        try
        {
            PassThruMsg mask = new() { ProtocolID = CAN, DataSize = 4 };
            PassThruMsg patt = new() { ProtocolID = CAN, DataSize = 4 }; // mask 0 → pass everything
            var filter = _n.PassThruStartMsgFilter(ch, PASS_FILTER, &mask, &patt, null, out _);
            if (filter != 0) throw new IOException("Filtru CAN brut: " + ErrorText(filter));

            for (int id = fromId; id <= toId; id++)
            {
                ct.ThrowIfCancellationRequested();
                if (id == 0x7DF) continue; // OBD functional id
                progress?.Invoke(id - fromId, toId - fromId + 1);
                _n.PassThruIoctl(ch, CLEAR_RX_BUFFER, IntPtr.Zero, IntPtr.Zero);

                PassThruMsg tx = new() { ProtocolID = CAN, DataSize = 12 };
                PutId(tx.Data, id);
                tx.Data[4] = 0x02; tx.Data[5] = 0x3E; tx.Data[6] = 0x00;
                for (int i = 7; i < 12; i++) tx.Data[i] = 0x55;
                uint num = 1;
                if (_n.PassThruWriteMsgs(ch, &tx, ref num, 100) != 0) continue;

                var until = Environment.TickCount64 + waitMs;
                while (Environment.TickCount64 < until)
                {
                    PassThruMsg rx = new();
                    uint rn = 1;
                    _n.PassThruReadMsgs(ch, &rx, ref rn, 10);
                    if (rn == 0 || (rx.RxStatus & TX_MSG_TYPE) != 0 || rx.DataSize < 7) continue;
                    int rid = (rx.Data[0] << 24) | (rx.Data[1] << 16) | (rx.Data[2] << 8) | rx.Data[3];
                    if (rid == id) continue;
                    byte d0 = rx.Data[4], d1 = rx.Data[5], d2 = rx.Data[6];
                    if ((d0 == 0x02 && d1 == 0x7E && d2 == 0) || (d0 == 0x03 && d1 == 0x7F && d2 == 0x3E && rx.DataSize >= 8 && rx.Data[7] is not (0x25 or 0x78)))
                    {
                        if (!seen.TryGetValue(id, out var set)) seen[id] = set = new HashSet<int>();
                        set.Add(rid & 0x7FF);
                    }
                }
            }
        }
        finally
        {
            _n.PassThruDisconnect(ch);
            ConnectIso();
        }

        // A request id answered by 2+ ECUs is a functional (broadcast) id, not a physical pair.
        // Keep only 1:1 pairs; responders seen only on functional ids are returned as orphans so the
        // caller can look for their physical request id (Mercedes: resp + 0x80, OBD: resp - 8).
        var pairs = new SortedDictionary<int, int>(); // resp → req
        foreach (var (req, resps) in seen.OrderBy(kv => kv.Key))
            if (resps.Count == 1)
            {
                var resp = resps.First();
                if (!pairs.ContainsKey(resp)) pairs[resp] = req;
            }
        var orphans = seen.Where(kv => kv.Value.Count > 1).SelectMany(kv => kv.Value)
            .Distinct().Where(r => !pairs.ContainsKey(r)).OrderBy(r => r).ToList();
        FunctionalIds = seen.Where(kv => kv.Value.Count > 1).Select(kv => kv.Key).ToList();
        return (pairs.Select(kv => (kv.Value << 16) | kv.Key).OrderBy(x => x).ToList(), orphans);
    }

    /// <summary>Functional request ids found by the last <see cref="ScanCan11"/> (for the log).</summary>
    public List<int> FunctionalIds { get; private set; } = new();
private void EnsureRaw()
    {
        if (_rawOpen) return;
        if (_hasFilter) { _n.PassThruStopMsgFilter(_chan, _filterId); _hasFilter = false; }
        if (_connected) { _n.PassThruDisconnect(_chan); _connected = false; }
        var rc = _n.PassThruConnect(_dev, CAN, _is29 ? CAN_29BIT_ID : 0u, 500000, out _rawChan);
        if (rc != 0) throw new IOException(LastError = "Canal CAN brut: " + ErrorText(rc));
        _rawOpen = true;
        PassThruMsg mask = new() { ProtocolID = CAN, DataSize = 4 };
        PassThruMsg patt = new() { ProtocolID = CAN, DataSize = 4 };
        var f = _n.PassThruStartMsgFilter(_rawChan, PASS_FILTER, &mask, &patt, null, out _);
        if (f != 0) { var t = ErrorText(f); LeaveRaw(); throw new IOException(LastError = "Filtru CAN brut: " + t); }
        _n.PassThruIoctl(_rawChan, CLEAR_RX_BUFFER, IntPtr.Zero, IntPtr.Zero);
    }

    private void LeaveRaw()
    {
        if (!_rawOpen) return;
        try { _n.PassThruDisconnect(_rawChan); } catch { }
        _rawOpen = false;
        if (!ConnectIso()) throw new IOException(LastError);
        if (_respId != 0)
        {
            StartFlowControlFilter();
            _n.PassThruIoctl(_chan, CLEAR_RX_BUFFER, IntPtr.Zero, IntPtr.Zero);
        }
    }

    public void SendRaw(int id, byte[] data)
    {
        if (data.Length > 8) throw new IOException("Cadru prea lung (max 8 octeți).");
        if (id > 0x7FF && !_is29) throw new IOException($"ID {id:X} cere 29 biți, profilul este 11 biți.");
        EnsureRaw();
        PassThruMsg tx = new() { ProtocolID = CAN, TxFlags = _is29 ? CAN_29BIT_ID : 0u };
        PutId(tx.Data, id);
        for (int i = 0; i < data.Length; i++) tx.Data[4 + i] = data[i];
        tx.DataSize = (uint)(4 + data.Length);
        uint num = 1;
        var rc = _n.PassThruWriteMsgs(_rawChan, &tx, ref num, 500);
        if (rc != 0 || num != 1) throw new IOException($"PassThruWriteMsgs: {ErrorText(rc)}");
    }

    public bool ListenRaw(int id, Func<byte[], bool> onFrame, int timeoutMs)
    {
        EnsureRaw();
        var until = Environment.TickCount64 + timeoutMs;
        while (true)
        {
            var left = until - Environment.TickCount64;
            if (left <= 0) return false;
            PassThruMsg rx = new();
            uint rn = 1;
            var read = _n.PassThruReadMsgs(_rawChan, &rx, ref rn, (uint)Math.Min(left, 50));
            if (read is 0x09 or 0x10) continue;
            if (read != 0) throw new IOException($"PassThruReadMsgs: {ErrorText(read)}");
            if (rn == 0) continue;
            if ((rx.RxStatus & TX_MSG_TYPE) != 0 || rx.DataSize <= 4) continue;
            int rid = (rx.Data[0] << 24) | (rx.Data[1] << 16) | (rx.Data[2] << 8) | rx.Data[3];
            if (rid != id) continue;
            int n = (int)rx.DataSize - 4;
            var d = new byte[n];
            for (int i = 0; i < n; i++) d[i] = rx.Data[4 + i];
            if (onFrame(d)) return true;
        }
    }
    public int ListenAny(Action<int, byte[]> onFrame, int idleTimeoutMs, CancellationToken ct)
    {
        EnsureRaw();
        int count = 0;
        var last = Environment.TickCount64;
        while (!ct.IsCancellationRequested && Environment.TickCount64 - last <= idleTimeoutMs)
        {
            PassThruMsg rx = new();
            uint rn = 1;
            var read = _n.PassThruReadMsgs(_rawChan, &rx, ref rn, 50);
            if (read is 0x09 or 0x10) continue;
            if (read != 0) throw new IOException($"PassThruReadMsgs: {ErrorText(read)}");
            if (rn == 0 || (rx.RxStatus & TX_MSG_TYPE) != 0 || rx.DataSize <= 4) continue;
            int rid = (rx.Data[0] << 24) | (rx.Data[1] << 16) | (rx.Data[2] << 8) | rx.Data[3];
            int n = (int)rx.DataSize - 4;
            var d = new byte[n];
            for (int i = 0; i < n; i++) d[i] = rx.Data[4 + i];
            last = Environment.TickCount64;
            count++;
            onFrame(rid, d);
        }
        return count;
    }
    public double? ReadBatteryVoltage()
    {
        if (!_opened) return null;
        uint mv = 0;
        var rc = _n.PassThruIoctl(_dev, READ_VBATT, IntPtr.Zero, (IntPtr)(&mv));
        if (rc != 0 || mv == 0) return null;
        return mv / 1000.0;
    }

    public void Dispose()
    {
        try { if (_rawOpen) _n.PassThruDisconnect(_rawChan); } catch { }
        try { if (_hasFilter) _n.PassThruStopMsgFilter(_chan, _filterId); } catch { }
        try { if (_connected) _n.PassThruDisconnect(_chan); } catch { }
        try { if (_opened) _n.PassThruClose(_dev); } catch { }
        _connected = _opened = _hasFilter = _rawOpen = false;
        _n.Dispose();
    }
}
