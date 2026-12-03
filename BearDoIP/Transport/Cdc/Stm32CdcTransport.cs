using System.Diagnostics;
using System.IO.Ports;
using System.Text;
using System.Globalization;

namespace BearDoIP.Transport.Cdc;

public sealed class Stm32CdcTransport : IUdsTransport
{
    private readonly string _portName;
    private readonly bool _extended;
    private SerialPort? _port;
    private uint _tx, _rx;
    private bool _target, _ready;
    private string _mode = "";
    public string Name => "BEAR STM32 " + _portName + " " + _mode;
    public string LastError { get; private set; } = "";
    public int ProbeTimeoutMs => 250;
    public Stm32CdcTransport(string portName, bool extended)
    { _portName = portName; _extended = extended; }
    public static string[] ListPorts() => SerialPort.GetPortNames().OrderBy(x => x).ToArray();

    public bool Open()
    {
        Dispose();
        LastError = "";
        try
        {
            _port = new SerialPort(_portName, 115200, Parity.None, 8, StopBits.One)
            { Encoding = Encoding.ASCII, NewLine = "\n", ReadTimeout = 100, WriteTimeout = 1000,
              Handshake = Handshake.None, DtrEnable = true, RtsEnable = false };
            _port.Open();
            _port.DiscardInBuffer();
            var reply = Exchange("HELLO", 2500);
            if (reply is not ("HELLO STM32H523 BEAR1 BENCH" or "HELLO STM32H523 BEAR1 CAN_RO"))
                throw new IOException("Identificare/protocol incompatibil: " + reply);
            _mode = reply.EndsWith("BENCH", StringComparison.Ordinal) ? "BENCH" : "CAN_RO";
            _ready = true;
            return true;
        }
        catch (Exception ex) { LastError = ex.Message; Dispose(); return false; }
    }
    public void SetTarget(int ecuAddress, bool is29bit = true)
    {
        _target = false;
        if (!_ready || _port?.IsOpen != true) throw new IOException("CDC deconectat.");
        if (is29bit != _extended) throw new ArgumentException("Format CAN diferit de profil.");
        (_tx, _rx) = CdcProtocol.Target(ecuAddress, _extended);
        _target = true;
    }
    public byte[] Request(byte[] uds, int timeoutMs = 3000)
    {
        if (!_target || !_ready) throw new IOException("CDC: selectează ECU.");
        if (!CdcProtocol.IsReadOnly(uds))
            throw new NotSupportedException("STM32 CDC TEST: numai citire; scrierile sunt blocate.");
        int t = Math.Clamp(timeoutMs, 100, 10000);
        var cmd = FormattableString.Invariant($"UDS 1 500000 {(_extended ? 29 : 11)} {_tx:X} {_rx:X} {t} {Convert.ToHexString(uds)}");
        try { return CdcProtocol.ParseRx(Exchange(cmd, t + 750)); }
        catch (TimeoutException) { LastError = "CDC: răspuns protocol absent; reconectează."; Dispose(); throw; }
        catch (IOException ex) { LastError = ex.Message; Dispose(); throw; }
        catch (FormatException ex) { LastError = ex.Message; Dispose(); throw; }
    }
    // Random request tag prevents accepting a stale reply after timeout or reconnect.
    private string Exchange(string command, int timeoutMs)
    {
        var port = _port ?? throw new IOException("CDC închis.");
        var tag = Guid.NewGuid().ToString("N");
        string prefix = "BEAR1 " + tag + " ";
        port.Write(prefix + command + "\n");
        var sw = Stopwatch.StartNew();
        var line = new StringBuilder();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            int b;
            try { b = port.ReadByte(); }
            catch (TimeoutException) { continue; }
            if (b < 0) throw new IOException("CDC EOF");
            if (b == 13) continue;
            if (b == 10)
            {
                var response = line.ToString(); line.Clear();
                if (response.StartsWith(prefix, StringComparison.Ordinal)) return response[prefix.Length..];
                continue;
            }
            if (b < 32 || b > 126 || line.Length >= CdcProtocol.MaxLine)
                throw new IOException("CDC: linie invalidă sau prea lungă.");
            line.Append((char)b);
        }
        throw new TimeoutException("CDC: timeout " + command.Split(' ')[0]);
    }
    public void Dispose()
    {
        _ready = _target = false;
        var p = _port; _port = null;
        if (p != null) { try { p.Close(); } finally { p.Dispose(); } }
    }
}
