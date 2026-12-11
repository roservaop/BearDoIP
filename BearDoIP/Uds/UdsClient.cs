using BearDoIP.Transport;

namespace BearDoIP.Uds;

public readonly record struct UdsResponse(byte[] Raw, bool Positive, int Nrc = -1, string? Error = null)
{
    public bool NoResponse => Raw.Length == 0 && Error == null;
    public int Sid => Raw.Length > 0 ? Raw[0] : -1;
    public string ToHex() => HexUtil.Of(Raw);

    public string Describe() => Error != null ? Error : NoResponse ? "fără răspuns"
        : Positive ? "OK"
        : Nrc >= 0 ? $"NRC 0x{Nrc:X2} – {NrcText.Name(Nrc)}"
        : "răspuns neașteptat: " + ToHex();

    public static bool Matches(byte sid, byte[] data) =>
        data.Length > 0 && (data[0] == (byte)(sid + 0x40) ||
        (data.Length == 3 && data[0] == 0x7F && data[1] == sid));

    public static bool IsPresence(byte[] data) =>
        data is [0x7E, 0x00] || (data is [0x7F, 0x3E, var nrc] && nrc != 0x78 && nrc != 0x25);

    public static UdsResponse From(byte sid, byte[] d)
    {
        if (d.Length == 0) return new UdsResponse(d, false);
        if (d[0] == 0x7F) return new UdsResponse(d, false, d.Length == 3 && d[1] == sid ? d[2] : -1);
        return new UdsResponse(d, d[0] == (byte)(sid + 0x40));
    }
}

/// <summary>UDS (ISO 14229) + the few OBD (SAE J1979) services we need, over any <see cref="IUdsTransport"/>.
/// Not thread-safe by design: always use it through <c>DiagSession.RunAsync</c>.</summary>
public sealed class UdsClient
{
    private readonly IUdsTransport _t;
    public UdsClient(IUdsTransport transport) => _t = transport;

    private bool _target29;
    public bool Is29Default { get; set; } = true;
    public int Target { get; private set; } = -1;
    public int DefaultTimeoutMs { get; set; } = 3000;

    /// <summary>Raised for every request (tx=true) and response (tx=false) — feeds the trace.</summary>
    public event Action<bool, int, byte[]>? Traffic;

    public void Select(int ecuAddress) => Select(ecuAddress, Is29Default);

    public void Select(int ecuAddress, bool is29)
    {
        if (ecuAddress == Target && _target29 == is29) return;
        Target = -1;
        _t.SetTarget(ecuAddress, is29);
        Target = ecuAddress;
        _target29 = is29;
    }

    /// <summary>Forget the cached target (after the transport re-opened its channel).</summary>
    public bool TrySelect(int address, Action<string> log)
    {
        try { Select(address); return true; }
        catch (IOException ex)
        {
            ResetTarget();
            string target = address > 0xFFFF ? $"0x{address >> 16:X3}/0x{address & 0xFFFF:X3}" : $"0x{address:X}";
            log($"Selectare ECU {target}: {ex.Message}");
            return false;
        }
    }

    public void ResetTarget() => Target = -1;

    public UdsResponse Send(byte[] req, int timeoutMs = 0)
    {
        if (req.Length == 0) return new UdsResponse(Array.Empty<byte>(), false);
        Traffic?.Invoke(true, Target, req);
        byte[] d;
        try { d = _t.Request(req, timeoutMs > 0 ? timeoutMs : DefaultTimeoutMs); }
        catch (IOException ex) { Traffic?.Invoke(false, Target, Array.Empty<byte>()); return new(Array.Empty<byte>(), false, Error: ex.Message); }
        Traffic?.Invoke(false, Target, d);
        return UdsResponse.From(req[0], d);
    }

    // ---- 0x10 / 0x11 / 0x3E ------------------------------------------------------------
    /// <summary>0x10 DiagnosticSessionControl (01=default, 02=programming, 03=extended).</summary>
    public UdsResponse DiagnosticSession(int sub) => Send(new byte[] { 0x10, (byte)sub });

    /// <summary>0x11 ECUReset (01=hard, 02=key off/on, 03=soft).</summary>
    public UdsResponse EcuReset(int sub) => Send(new byte[] { 0x11, (byte)sub });

    /// <summary>0x3E TesterPresent.</summary>
    public UdsResponse TesterPresent(int timeoutMs = 1500) => Send(new byte[] { 0x3E, 0x00 }, timeoutMs);

    // ---- 0x22 / 0x2E -------------------------------------------------------------------
    public UdsResponse ReadDid(int did, int timeoutMs = 0) =>
        Send(new byte[] { 0x22, (byte)(did >> 8), (byte)did }, timeoutMs);

    /// <summary>Data bytes of a 0x22 answer (after "62 DID DID"), or null.</summary>
    public byte[]? ReadDidData(int did, int timeoutMs = 0)
    {
        var r = ReadDid(did, timeoutMs);
        if (!r.Positive || r.Raw.Length < 3) return null;
        if (((r.Raw[1] << 8) | r.Raw[2]) != (did & 0xFFFF)) return null;
        return r.Raw[3..];
    }

    /// <summary>0x2E WriteDataByIdentifier. Level-gated by the caller.</summary>
    public UdsResponse WriteDid(int did, byte[] data)
    {
        var req = new byte[3 + data.Length];
        req[0] = 0x2E; req[1] = (byte)(did >> 8); req[2] = (byte)did;
        Array.Copy(data, 0, req, 3, data.Length);
        return Send(req, 5000);
    }

    // ---- 0x31 / 0x2F (level 1 procedures + level 2 actuators) --------------------------
    /// <summary>0x31 RoutineControl (01=start, 02=stop, 03=request results).</summary>
    public UdsResponse RoutineControl(int sub, int rid, byte[] data, int timeoutMs = 0)
    {
        var req = new byte[4 + data.Length];
        req[0] = 0x31; req[1] = (byte)sub; req[2] = (byte)(rid >> 8); req[3] = (byte)rid;
        Array.Copy(data, 0, req, 4, data.Length);
        return Send(req, timeoutMs > 0 ? timeoutMs : 8000);
    }

    /// <summary>0x2F InputOutputControlByIdentifier (level 2 — actuator tests).</summary>
    public UdsResponse IoControl(int did, byte[] controlRecord)
    {
        var req = new byte[3 + controlRecord.Length];
        req[0] = 0x2F; req[1] = (byte)(did >> 8); req[2] = (byte)did;
        Array.Copy(controlRecord, 0, req, 3, controlRecord.Length);
        return Send(req);
    }

    // ---- 0x27 (level 3 — only through an authorised ISecurityProvider) -----------------
    public UdsResponse SecuritySeed(int level) => Send(new byte[] { 0x27, (byte)level });

    public UdsResponse SecurityKey(int level, byte[] key)
    {
        var req = new byte[2 + key.Length];
        req[0] = 0x27; req[1] = (byte)(level + 1);
        Array.Copy(key, 0, req, 2, key.Length);
        return Send(req);
    }

    // ---- 0x19 / 0x14 -------------------------------------------------------------------
    /// <summary>0x19 02 reportDTCByStatusMask.</summary>
    public UdsResponse ReadDtcByStatus(int mask = 0xFF) => Send(new byte[] { 0x19, 0x02, (byte)mask });

    /// <summary>0x19 04 reportDTCSnapshotRecordByDTCNumber (freeze frame).</summary>
    public UdsResponse ReadDtcSnapshot(int raw3, int record = 0xFF) =>
        Send(new byte[] { 0x19, 0x04, (byte)(raw3 >> 16), (byte)(raw3 >> 8), (byte)raw3, (byte)record });

    /// <summary>0x19 06 reportDTCExtDataRecordByDTCNumber (counters, km, …).</summary>
    public UdsResponse ReadDtcExtended(int raw3, int record = 0xFF) =>
        Send(new byte[] { 0x19, 0x06, (byte)(raw3 >> 16), (byte)(raw3 >> 8), (byte)raw3, (byte)record });

    /// <summary>0x14 ClearDiagnosticInformation. Call only after explicit user confirmation.</summary>
    public UdsResponse ClearDtc(int group = 0xFFFFFF) =>
        Send(new byte[] { 0x14, (byte)(group >> 16), (byte)(group >> 8), (byte)group }, 10000);

    // ---- VIN ---------------------------------------------------------------------------
    /// <summary>VIN via UDS 22 F190, fallback OBD 09 02. Empty string if unavailable.</summary>
    public string ReadVin()
    {
        var d = ReadDidData(0xF190, 1500);
        var vin = d != null ? CleanVin(d) : "";
        if (vin.Length == 17) return vin;
        var r = Send(new byte[] { 0x09, 0x02 }, 1500);
        if (r.Positive && r.Raw.Length >= 19)
        {
            vin = CleanVin(r.Raw[2..]);
            if (vin.Length == 17) return vin;
        }
        return "";
    }

    private static string CleanVin(byte[] b)
    {
        var s = new string(b.Where(x => (x >= '0' && x <= '9') || (x >= 'A' && x <= 'Z'))
            .Select(x => (char)x).ToArray());
        return s.Length >= 17 ? s[..17] : s;
    }
    // ---- cadre CAN brute (nivel 2) -----------------------------------------------------
    public string LastRawError { get; private set; } = "";

    /// <summary>Trimite un cadru CAN brut, fără ISO-TP.</summary>
    public bool SendRawFrame(int id, byte[] data)
    {
        Traffic?.Invoke(true, id, data);
        try { _t.SendRaw(id, data); return true; }
        catch (Exception ex) when (ex is IOException or NotSupportedException)
        { LastRawError = ex.Message; Traffic?.Invoke(false, id, Array.Empty<byte>()); return false; }
    }

    /// <summary>Așteaptă un cadru pe id, cu prefixul dat la offsetul dat. Prefix gol = orice cadru pe id.</summary>
    public bool WaitRawFrame(int id, byte[] expect, int offset, int timeoutMs)
    {
        try
        {
            return _t.ListenRaw(id, d =>
            {
                Traffic?.Invoke(false, id, d);
                if (expect.Length == 0) return true;
                if (offset + expect.Length > d.Length) return false;
                for (int i = 0; i < expect.Length; i++)
                    if (d[offset + i] != expect[i]) return false;
                return true;
            }, timeoutMs);
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException)
        { LastRawError = ex.Message; return false; }
    }/// <summary>Ascultă toate cadrele. Întoarce numărul primit, sau -1 la eroare.</summary>
    public int MonitorRaw(Action<int, byte[]> onFrame, int idleTimeoutMs, CancellationToken ct)
    {
        try
        {
            return _t.ListenAny((id, d) => { Traffic?.Invoke(false, id, d); onFrame(id, d); }, idleTimeoutMs, ct);
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException)
        { LastRawError = ex.Message; return -1; }
    }
}
