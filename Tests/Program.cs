using System.Net;
using System.Net.Sockets;
using System.IO;
using BearDoIP.Transport;
using BearDoIP.Uds;

void Check(bool condition, string label)
{
    if (!condition) throw new Exception(label);
    Console.WriteLine("OK " + label);
}
Check(DtcCodec.ParseUds([0x59,2,0xFF]).Count == 0, "empty valid report");
Check(!DtcCodec.IsUdsReport([0x59,2,0xFF,1,2,3]), "truncated report");
Check(!DtcCodec.IsUdsReport([0x59,1,0xFF]), "wrong subfunction");
var code = DtcCodec.ParseUds([0x59,2,0xFF,4,1,0x13,2]).Single();
Check(code.Full == "P0401-13" && DtcCodec.IsRelevant(code.Status), "code and status");
Check(!UdsResponse.IsPresence([0x7F,0x3E,0x25]), "gateway subnet timeout");
Check(!UdsResponse.IsPresence([0x7F,0x22,0x11]), "unrelated negative response");
Check(!DtcCodec.IsObdReport([0x43,4,1,2]), "bad OBD count");
Check(!DtcCodec.IsRelevant(0x10) && !DtcCodec.IsRelevant(0x50), "incomplete tests alone excluded");
Check(BearDoIP.Modules.MercedesCanReference.Lookup("mb-211-219-can11", 0x070204A0) == "DTR [CAN C]" &&
      BearDoIP.Modules.MercedesCanReference.Lookup("mb-211-219-can11", 0x04A0) == null, "exact asymmetric pair required");
Check(BearDoIP.Modules.MercedesCanReference.Lookup("mb-211-219-can11", 0x066204E2) == "SAM_V [CAN B]" &&
      BearDoIP.Modules.MercedesCanReference.Lookup("mb-211-219-can11", 0x066207C2) == null, "CAN B diagnostic reply distinct from system status");
Check(BearDoIP.Modules.MercedesCanReference.Lookup("mb-can11", 0x066204E2) == null, "211/219 labels excluded from generic Mercedes profile");
Check(BearDoIP.Modules.MercedesCanReference.Lookup("mb-203-209-can11", 0x073D04FD) == "UBF [CAN B]" &&
      BearDoIP.Modules.MercedesCanReference.Lookup("mb-203-209-can11", 0x06BD04FD) == null, "UBF uses model-specific request");
Check(BearDoIP.Modules.MercedesCanReference.Lookup("mb-203-209-can11", 0x06B804F8) == "TPM [CAN B]" &&
      BearDoIP.Modules.MercedesCanReference.Lookup("mb-211-219-can11", 0x06B804F8) == "RDK [CAN B]", "model-specific tire pressure labels");
Check(BearDoIP.Core.VehicleCatalog.Series("WDD17700000000001") == "177" &&
      BearDoIP.Core.VehicleCatalog.Series("WDB20300000000001") == "203" &&
      BearDoIP.Core.VehicleCatalog.Series("XXX17700000000001") == null, "VIN series scoped to Mercedes");
Check(BearDoIP.Core.VehicleCatalog.Name177("fcw177.smr-d") == "Asistență la prevenirea coliziunii frontale (FCW177)" &&
      BearDoIP.Core.VehicleCatalog.Name177("EZS167_ODX") == "Contact electronic (EZS167)" &&
      BearDoIP.Core.VehicleCatalog.Name177("EZS167_2.2.0_00.28.00_RELEASED.pdx") == "Contact electronic (EZS167)" &&
      BearDoIP.Core.VehicleCatalog.Name177("FCW1770") == null, "embedded DTS variants exact matches");
var fake = new FilterFailure();
var probe = new UdsClient(fake);
var log = new List<string>();
Check(probe.TrySelect(1, log.Add) && !probe.TrySelect(2, log.Add) && probe.Target == -1 &&
      probe.TrySelect(3, log.Add) && log.Count == 1, "failed ECU selection permits next target");
using var listener = new TcpListener(IPAddress.Loopback,0);
listener.Start();
var server = Task.Run(() =>
{
    using var peer = listener.AcceptTcpClient();
    using var stream = peer.GetStream();
    stream.ReadTimeout = 4000;
    byte[] Receive()
    {
        var h = new byte[8]; stream.ReadExactly(h);
        var b = new byte[h[7]]; stream.ReadExactly(b); return b;
    }
    void Send(int type, params byte[] body)
    {
        stream.Write(new byte[]{2,253,(byte)(type>>8),(byte)type,0,0,0,(byte)body.Length});
        stream.Write(body);
    }
    Receive();
    Send(6,14,128,0x12,0x34,0x10,0,0,0,0);
    Receive();
    Send(0x8001,0x12,0x34,14,129,0x59,2,255);
    Send(0x8001,0x12,0x34,14,128,0x62,1,1);
    Send(0x8001,0x12,0x34,14,128,0x7F,0x19,0x78);
    Send(0x8001,0x12,0x34,14,128,0x59,2,255,4,1,19,2);
});
using var transport = new DoipTransport("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port);
Check(transport.Open(), "routing activation");
var client = new UdsClient(transport);
client.Select(0x1234);
var response = client.ReadDtcByStatus();
Check(response.Positive && DtcCodec.ParseUds(response.Raw).Single() == code, "TCP exchange filters tester, SID and pending response");
await server;
var lockProc = System.Text.Json.JsonSerializer.Deserialize<BearDoIP.Modules.ProcedureDef>(
    BearDoIP.Core.Templates.CentralLockUnlock, BearDoIP.Core.DataFiles.Json)!;
Check(lockProc.Steps.Count(s => s.Kind == "rawframe") == 7, "descuierea are 7 cadre de comanda");
Check(lockProc.Steps.Count(s => s.Kind == "waitframe") == 2, "descuierea are 2 confirmari de stare");
Check(lockProc.Problems().All(p => !p.Contains("necunoscut")), "tipurile noi sunt recunoscute");
var lockProc2 = System.Text.Json.JsonSerializer.Deserialize<BearDoIP.Modules.ProcedureDef>(
    BearDoIP.Core.Templates.CentralLockLock, BearDoIP.Core.DataFiles.Json)!;
Check(lockProc2.Steps.Single(s => s.Frame == "0x050B").Data == "00 0B 00 00 08 00 00 00", "incuierea difera la 050B");
Check(new BearDoIP.Modules.ProcedureDef { Steps = { new BearDoIP.Modules.ProcStep { Type = "rawframe" } } }
    .Problems().Any(p => p.Contains("ID de cadru")), "cadru fara ID raportat");
sealed class FilterFailure : IUdsTransport
{
    public string Name => "Test";
    public bool Open() => true;
    public void SetTarget(int ecuAddress, bool is29bit = true)
    {
        if (ecuAddress == 2) throw new IOException("Filter failed");
    }
    public byte[] Request(byte[] uds, int timeoutMs = 3000) => [];
    public void Dispose() { }
}
