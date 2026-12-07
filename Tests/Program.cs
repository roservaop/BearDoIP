using System.Net;
using System.Net.Sockets;
using BearDoIP.Transport;
using BearDoIP.Uds;

var testDir = Path.Combine(AppContext.BaseDirectory, "Catalog");
Directory.CreateDirectory(testDir);
var testFile = Path.Combine(testDir, "SMRX.tsv");
if (!File.Exists(testFile))
{
    File.WriteAllText(testFile, "Variant\tODX\tRevision\nDEMO_ECU\t2.2.0\t01.00.00\n");
    try
    {
        if (BearDoIP.Core.VehicleCatalog.Definition("ODX_D_TEMP_INPUT_DEMO_ECU_2.2.0_01.00.00_RELEASED.pdx")?.Variant != "DEMO_ECU" ||
            BearDoIP.Core.VehicleCatalog.Definition("DEMO_ECU_UNKNOWN") != null) throw new Exception("SMRX lookup failed");
    }
    finally { File.Delete(testFile); }
}
void Check(bool condition, string label)
{
    if (!condition) throw new Exception(label);
    Console.WriteLine("OK " + label);
}
var canFilter = BearDoIP.Transport.J2534.CanIdFilter.Parse("0x7E4, 7EC / 18DAF110");
Check(canFilter.Matches(0x7E4) && canFilter.Matches(0x7EC) && canFilter.Matches(0x18DAF110) && !canFilter.Matches(0x7E0), "CAN exact ID filter");
Check(BearDoIP.Transport.J2534.CanIdFilter.Parse("").Matches(0x123), "empty CAN filter captures all");
try { BearDoIP.Transport.J2534.CanIdFilter.Parse("20000000"); throw new Exception("Invalid CAN filter accepted"); }
catch (FormatException) { }
Check(BearDoIP.Core.W907Identity.IsKnownVin("WDB907633KP068176") &&
    BearDoIP.Core.W907Identity.IsKnownVin("W1V3KDFZ1SP772465") &&
    !BearDoIP.Core.W907Identity.IsKnownVin("WDD17700000000001"), "W907 VIN scope");
Check(BearDoIP.Core.W907Identity.ConfirmedName(0x07E007E8, [0x00,0x22,0x3F,0x01]) == "CDI – OM654 (MRD1)" &&
    BearDoIP.Core.W907Identity.ConfirmedName(0x07E007E8, [0x02,0x32,0x03]) == "CDI – OM651" &&
    BearDoIP.Core.W907Identity.ConfirmedName(0x07E407EC, [0x00,0x22,0x3F]) == null, "exact ECU variant prefix");
var cdcPair = BearDoIP.Transport.Cdc.CdcProtocol.Target(0x07E407EC, false);
Check(cdcPair.Tx == 0x7E4 && cdcPair.Rx == 0x7EC, "CDC paired addresses");
var cdcObd = BearDoIP.Transport.Cdc.CdcProtocol.Target(0x7E8, false);
Check(cdcObd.Tx == 0x7E0 && cdcObd.Rx == 0x7E8, "CDC OBD addressing");
var cdc29 = BearDoIP.Transport.Cdc.CdcProtocol.Target(0x10, true);
Check(cdc29.Tx == 0x18DA10F1 && cdc29.Rx == 0x18DAF110, "CDC extended addressing");
Check(BearDoIP.Transport.Cdc.CdcProtocol.IsReadOnly([0x22,0xF1,0x90]) &&
      BearDoIP.Transport.Cdc.CdcProtocol.IsReadOnly([0x19,2,0xFF]) &&
      !BearDoIP.Transport.Cdc.CdcProtocol.IsReadOnly([0x27,1]) &&
      !BearDoIP.Transport.Cdc.CdcProtocol.IsReadOnly([0x14,0xFF,0xFF,0xFF]), "CDC read-only policy");
Check(BearDoIP.Transport.Cdc.CdcProtocol.ParseRx("RX 62F19000").SequenceEqual(new byte[] {0x62,0xF1,0x90,0}), "CDC response parsing");
var monitor = BearDoIP.Modules.ServiceMonitorCatalog.Find("w907_l2_scr_pump_check")!;
Check(monitor.Ecu == 0x07E407EC && monitor.Variant == "001D30" && monitor.Metrics.Count == 3, "service monitor fixed ECU and variant");
Check(Math.Abs(monitor.Metrics[0].Decode([0x1B,0x52])!.Value - 6.830078125) < 0.000001, "pressure test scale");
Check(monitor.Metrics[0].Decode([0xFE,0x00]) == -0.5 && monitor.Metrics[0].Decode([0x01]) == null, "signed pressure and truncated payload");
Check(BearDoIP.Modules.ServiceMonitorCatalog.Find("unknown") == null, "unknown monitor blocked");
Check(BearDoIP.Modules.ServiceMonitorCatalog.Find("w907_l2_assyst_check")!.Metrics[0].Decode([0x00,0xA7,0xE7]) == 42983, "IC mileage");
var ev = new BearDoIP.Modules.ServiceEvidence();
ev.Observe("0x7EC","057103030302");
Check(ev.ScrRows.All(x => x.Completari == 0), "evidence rejects truncated frame");
ev.Observe("0x7EC","077103030302007F");
Check(ev.ScrRows[0].Completari == 1, "evidence terminal response");
ev.Observe("0x7E4","077103030302007F");
Check(ev.ScrRows[0].Completari == 1, "evidence ignores request address");
ev.Observe("0x5C1","06710104070000");
ev.Observe("0x5C1","067101040700FF");
Check(ev.AssystPositive == 1 && ev.AssystOther == 1, "ASSYST distinction");
Check(DtcCodec.ParseUds([0x59,2,0xFF]).Count == 0, "empty valid report");
Check(!DtcCodec.IsUdsReport([0x59,2,0xFF,1,2,3]), "truncated report");
Check(!DtcCodec.IsUdsReport([0x59,1,0xFF]), "wrong subfunction");
Check(DtcCodec.ParseUds([0x59,2,0x20,1,2,3,1]).Count == 0, "unsupported status bits excluded");
Check(DtcCodec.ParseUds([0x59,2,0x20,1,2,3,0x21]).Single().Status == 0x20, "history is not active");
Check(!DtcCodec.MatchesView(0x20, false) && DtcCodec.MatchesView(0x20, true), "history requires explicit selection");
Check(!DtcCodec.MatchesView(0x50, true) && DtcCodec.MatchesView(0x28, false), "incomplete alone excluded; confirmed retained");
Check(BearDoIP.Core.VehicleCatalog.DiagnosticName("IC177_IC_E033") == "Tablou de bord (IC177)" &&
      BearDoIP.Core.VehicleCatalog.DiagnosticName("IC177_UNKNOWN") == null, "exact ECU variant family");
Check(!DtcCodec.IsObdReport([0x43, 2, 1, 0x12, 0x34]), "truncated CAN OBD count rejected");
Check(DtcCodec.ParseObd([0x43, 1, 1, 0x23], 8).Single().Code == "P0123", "CAN OBD count not part of code");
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

await BearDoIP.Modules.ScrSimulationTests.Run(Check);

var w177TestVin = "W1K3G8EB0SJ000000";
Check(BearDoIP.Core.W177Identity.Count == 30, "W177 reference 30 observed response IDs");
Check(BearDoIP.Core.W177Identity.ConfirmedName(w177TestVin,0x07E007E8,[0,0x59,7]) == "ME – M282M (MRG5)", "W177 petrol identity");
Check(BearDoIP.Core.W177Identity.ConfirmedName(w177TestVin,0x06000580,[0,0x85,0x10]) == "DMFL177 – ușă față stânga", "W177 door identity");
Check(BearDoIP.Core.W177Identity.ConfirmedName(w177TestVin,0x07E007E8,[0,0x22,0x3F]) == null &&
    BearDoIP.Core.W177Identity.ConfirmedName("WDB907633KP000000",0x07E007E8,[0,0x59,7]) == null, "W177 scope and variant mismatch");
Check(BearDoIP.Core.W177Identity.Describe(w177TestVin,"B1FBE",0x97) != null &&
    BearDoIP.Core.W177Identity.Describe(w177TestVin,"B1FBE",0x00) == null, "W177 exact DTC subtype");

BearDoIP.Modules.UdsSequenceTests.Run(Check);

BearDoIP.Modules.UdsCsvImportTests.Run(Check);

BearDoIP.Modules.CanCsvViewerTests.Run(Check);

BearDoIP.Modules.OeEventTests.Run(Check);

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
