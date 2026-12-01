using System.Net;
using System.Net.Sockets;

namespace BearDoIP.Transport;

/// <summary>
/// ISO 13400 (DoIP) transport. Works against a DoIP gateway or a VCI that bridges the car's
/// DoIP segment onto the PC network (e.g. SDConnect 4 in DoIP mode, or our own STM32 VCI).
/// </summary>
public sealed class DoipTransport : IUdsTransport
{
    private readonly string _host;
    private readonly int _port;
    private readonly int _sourceAddr;
    private TcpClient? _tcp;
    private NetworkStream? _stream;
    private int _target;

    /// <summary>Logical address of the DoIP entity (gateway) from routing activation.</summary>
    public int EntityAddr { get; private set; }

    /// <summary>Functional logical address used for fast ECU discovery (ISO 13400 default 0xE400).</summary>
    public int FunctionalAddr { get; set; } = 0xE400;

    public string Name => $"DoIP {_host}";
    public int ProbeTimeoutMs => 400;

    // payload types
    private const int PtVehicleIdReq = 0x0001;
    private const int PtVehicleAnnounce = 0x0004;
    private const int PtRoutingActReq = 0x0005;
    private const int PtRoutingActResp = 0x0006;
    private const int PtAliveReq = 0x0007;
    private const int PtAliveResp = 0x0008;
    private const int PtDiag = 0x8001;
    private const int PtDiagAck = 0x8002;
    private const int PtDiagNack = 0x8003;
    private const int RoutingOk = 0x10;

    public DoipTransport(string host, int port = 13400, int sourceAddr = 0x0E80)
    {
        _host = host;
        _port = port;
        _sourceAddr = sourceAddr;
    }

    public bool Open()
    {
        _tcp = new TcpClient { NoDelay = true };
        if (!_tcp.ConnectAsync(IPAddress.Parse(ResolveHost(_host)), _port).Wait(3000))
            return false;
        _stream = _tcp.GetStream();
        return RoutingActivation();
    }

    private static string ResolveHost(string host)
    {
        if (IPAddress.TryParse(host, out _)) return host;
        var addrs = Dns.GetHostAddresses(host);
        return addrs.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)?.ToString() ?? host;
    }

    private bool RoutingActivation(int activationType = 0x00)
    {
        var payload = new byte[7];
        payload[0] = (byte)(_sourceAddr >> 8);
        payload[1] = (byte)_sourceAddr;
        payload[2] = (byte)activationType;
        Send(PtRoutingActReq, payload);
        var (pt, resp) = Recv(3000);
        if (pt != PtRoutingActResp || resp.Length < 9 || ((resp[0] << 8) | resp[1]) != _sourceAddr) return false;
        EntityAddr = (resp[2] << 8) | resp[3];
        return resp[4] == RoutingOk;
    }

    public void SetTarget(int ecuAddress, bool is29bit = true) => _target = ecuAddress;

    public byte[] Request(byte[] uds, int timeoutMs = 3000)
    {
        if (_stream == null) return Array.Empty<byte>();
        Drain();
        SendDiag(_target, uds);
        var pendingLimit = Environment.TickCount64 + timeoutMs + 30000;

        var until = Environment.TickCount64 + timeoutMs;
        while (true)
        {
            var left = until - Environment.TickCount64;
            if (left <= 0) return Array.Empty<byte>();
            var (pt, resp) = Recv((int)left);
            switch (pt)
            {
                case PtDiagAck:
                    continue; // positive ack, the real answer follows
                case PtDiagNack:
                    if (resp.Length < 5 || ((resp[2] << 8) | resp[3]) != _sourceAddr || ((resp[0] << 8) | resp[1]) != _target) continue;
                    throw new IOException($"DoIP NACK 0x{resp[4]:X2} pentru 0x{_target:X4}");
                case PtAliveReq:
                    Send(PtAliveResp, Addr2(_sourceAddr));
                    continue;
                case PtDiag:
                    if (resp.Length <= 4) continue;
                    var src = (resp[0] << 8) | resp[1];
                    if (src != _target || ((resp[2] << 8) | resp[3]) != _sourceAddr) continue; // stray answer from another ECU
                    var outp = resp[4..];
                    if (!BearDoIP.Uds.UdsResponse.Matches(uds[0], outp)) continue;
                    if (outp.Length == 3 && outp[0] == 0x7F && outp[2] == 0x78)
                    {
                        until = Math.Min(pendingLimit, Environment.TickCount64 + 5000); // P2* extended timing
                        continue;
                    }
                    return outp;
                case -1:
                    return Array.Empty<byte>();
                default:
                    continue;
            }
        }
    }

    /// <summary>Functional TesterPresent: every ECU behind the gateway that answers is listed.</summary>
    public List<int>? DiscoverEcus(int timeoutMs)
    {
        if (_stream == null) return null;
        var found = new SortedSet<int>();
        Drain();
        SendDiag(FunctionalAddr, new byte[] { 0x3E, 0x00 });
        var until = Environment.TickCount64 + timeoutMs;
        while (true)
        {
            var left = until - Environment.TickCount64;
            if (left <= 0) break;
            var (pt, resp) = Recv((int)left);
            if (pt == -1 || pt == PtDiagNack) break;
            if (pt == PtAliveReq) { Send(PtAliveResp, Addr2(_sourceAddr)); continue; }
            if (pt == PtDiag && resp.Length >= 6 && ((resp[2] << 8) | resp[3]) == _sourceAddr &&
                BearDoIP.Uds.UdsResponse.IsPresence(resp[4..])) found.Add((resp[0] << 8) | resp[1]);
        }
        return found.ToList();
    }

    // ---- UDP discovery (static helper) ---------------------------------------------------
    public readonly record struct Entity(string Ip, int LogicalAddr, string Vin);

    public static List<Entity> Discover(int timeoutMs = 1500, string broadcast = "255.255.255.255")
    {
        var found = new Dictionary<string, Entity>();
        try
        {
            using var udp = new UdpClient { EnableBroadcast = true };
            udp.Client.ReceiveTimeout = timeoutMs;
            var req = Header(PtVehicleIdReq, Array.Empty<byte>());
            udp.Send(req, req.Length, new IPEndPoint(IPAddress.Parse(broadcast), 13400));
            var until = Environment.TickCount64 + timeoutMs;
            while (Environment.TickCount64 < until)
            {
                IPEndPoint? ep = null;
                byte[] pkt;
                try { pkt = udp.Receive(ref ep); }
                catch { break; }
                var e = ParseAnnounce(pkt, ep);
                if (e is { } ent) found[$"{ent.Ip}/{ent.LogicalAddr}"] = ent;
            }
        }
        catch { /* ignore discovery errors */ }
        return found.Values.ToList();
    }

    private static Entity? ParseAnnounce(byte[] d, IPEndPoint? ep)
    {
        if (d.Length < 8 || ((d[2] << 8) | d[3]) != PtVehicleAnnounce) return null;
        var p = d[8..];
        if (p.Length < 19) return null;
        var vin = System.Text.Encoding.ASCII.GetString(p, 0, 17).Trim('\0', ' ');
        var la = (p[17] << 8) | p[18];
        return new Entity(ep?.Address.ToString() ?? "", la, vin);
    }

    // ---- framing -------------------------------------------------------------------------
    private static byte[] Addr2(int a) => new[] { (byte)(a >> 8), (byte)a };

    private void SendDiag(int target, byte[] uds)
    {
        var payload = new byte[4 + uds.Length];
        payload[0] = (byte)(_sourceAddr >> 8);
        payload[1] = (byte)_sourceAddr;
        payload[2] = (byte)(target >> 8);
        payload[3] = (byte)target;
        Array.Copy(uds, 0, payload, 4, uds.Length);
        Send(PtDiag, payload);
    }

    private static byte[] Header(int payloadType, byte[] payload)
    {
        var h = new byte[8 + payload.Length];
        h[0] = 0x02; h[1] = 0xFD;
        h[2] = (byte)(payloadType >> 8); h[3] = (byte)payloadType;
        var len = payload.Length;
        h[4] = (byte)(len >> 24); h[5] = (byte)(len >> 16);
        h[6] = (byte)(len >> 8); h[7] = (byte)len;
        Array.Copy(payload, 0, h, 8, payload.Length);
        return h;
    }

    private void Send(int payloadType, byte[] payload)
    {
        var frame = Header(payloadType, payload);
        _stream!.Write(frame, 0, frame.Length);
        _stream.Flush();
    }

    /// <summary>Throw away late answers from a previous request so they can't be mistaken for the next one.</summary>
    private void Drain()
    {
        try
        {
            while (_stream != null && _stream.DataAvailable)
            {
                var (pt, _) = Recv(200);
                if (pt == -1) break;
                if (pt == PtAliveReq) Send(PtAliveResp, Addr2(_sourceAddr));
            }
        }
        catch { /* ignore */ }
    }

    private (int, byte[]) Recv(int timeoutMs)
    {
        try
        {
            _stream!.ReadTimeout = Math.Max(20, timeoutMs);
            var h = ReadExactly(8);
            if (h == null) return (-1, Array.Empty<byte>());
            if (h[0] != 0x02 || h[1] != 0xFD) return (-1, Array.Empty<byte>());
            var pt = (h[2] << 8) | h[3];
            var len = (h[4] << 24) | (h[5] << 16) | (h[6] << 8) | h[7];
            if (len < 0 || len > (1 << 20)) return (-1, Array.Empty<byte>());
            _stream.ReadTimeout = 2000; // the rest of a started frame comes right away
            var body = len == 0 ? Array.Empty<byte>() : ReadExactly(len);
            if (body == null) return (-1, Array.Empty<byte>());
            return (pt, body);
        }
        catch { return (-1, Array.Empty<byte>()); }
    }

    private byte[]? ReadExactly(int n)
    {
        var buf = new byte[n];
        var off = 0;
        while (off < n)
        {
            var r = _stream!.Read(buf, off, n - off);
            if (r <= 0) return null;
            off += r;
        }
        return buf;
    }

    public void Dispose()
    {
        try { _stream?.Dispose(); } catch { }
        try { _tcp?.Dispose(); } catch { }
        _stream = null;
    }
}
