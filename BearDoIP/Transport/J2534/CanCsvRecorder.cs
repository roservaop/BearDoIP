using System.Globalization;
using System.Text;

namespace BearDoIP.Transport.J2534;

internal static unsafe class CanCsvRecorder
{
    private const uint Can = 5, PassFilter = 1, Extended = 0x100, Both = 0x800;
    private const int Timeout = 9, BufferEmpty = 0x10, Overflow = 0x12;

    private static void Check(int code, string operation)
    {
        if (code != 0) throw new IOException(operation + " — " + J2534Transport.ErrorText(code));
    }

    public static void Record(string dll, uint baud, uint mode, string path,
        CancellationToken stop, IProgress<CanCaptureStats> progress, CanIdFilter filter)
    {
        using var api = new J2534Native(dll);
        Check(api.PassThruOpen(IntPtr.Zero, out uint device), "Deschidere adaptor");
        try
        {
            RecordOnDevice(api, device, baud, mode, path, stop, progress, filter);
        }
        finally { api.PassThruClose(device); }
    }

    internal static void RecordOnDevice(J2534Native api, uint device, uint baud, uint mode, string path,
        CancellationToken stop, IProgress<CanCaptureStats> progress, CanIdFilter filter)
    {
        Check(api.PassThruConnect(device, Can, mode, baud, out uint channel), "Deschidere CAN brut");
        try
        {
            if (mode != Extended) AllowAll(api, channel, 0);
            if (mode != 0) AllowAll(api, channel, Extended);
            using var output = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(true));
            output.WriteLine("timestamp_adapter_us,can_id,id_bits,dlc,data_hex");
            output.Flush();
            ReadFrames(api, channel, output, stop, progress, filter);
        }
        finally { api.PassThruDisconnect(channel); }
    }

    private static void AllowAll(J2534Native api, uint channel, uint flags)
    {
        PassThruMsg mask = new() { ProtocolID = Can, TxFlags = flags, DataSize = 4 };
        PassThruMsg pattern = mask;
        Check(api.PassThruStartMsgFilter(channel, PassFilter, &mask, &pattern, null, out _), "Filtru recepție");
    }

    private static void ReadFrames(J2534Native api, uint channel, StreamWriter output,
        CancellationToken stop, IProgress<CanCaptureStats> progress, CanIdFilter filter)
    {
        const int batchSize = 64;
        var batch = new PassThruMsg[batchSize];
        long frames = 0, total = 0, overflows = 0, lastTotal = 0;
        long start = Environment.TickCount64, lastFrame = start, lastUpdate = start, nextUpdate = start + 500;
        fixed (PassThruMsg* messages = batch)
        {
            while (!stop.IsCancellationRequested)
            {
                uint count = batchSize;
                int rc = api.PassThruReadMsgs(channel, messages, ref count, 50);
                if (rc == Overflow) overflows++;
                else if (rc != Timeout && rc != BufferEmpty) Check(rc, "Citire CAN");
                if (count > batchSize) throw new IOException("Număr de cadre invalid de la driver.");
                for (int i = 0; i < count; i++)
                {
                    var msg = messages + i;
                    if (msg->ProtocolID != Can || msg->DataSize is < 4 or > 12 || (msg->RxStatus & 0x0B) != 0) continue;
                    bool extended = (msg->RxStatus & Extended) != 0;
                    var bytes = new ReadOnlySpan<byte>(msg->Data, (int)msg->DataSize);
                    uint id = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes);
                    total++;
                    lastFrame = Environment.TickCount64;
                    if (!filter.Matches(id)) continue;
                    string hexId = id.ToString(extended ? "X8" : "X3", CultureInfo.InvariantCulture);
                    output.WriteLine(FormattableString.Invariant($"{msg->Timestamp},0x{hexId},{(extended ? 29 : 11)},{bytes.Length - 4},{Convert.ToHexString(bytes[4..])}"));
                    frames++;
                }
                if (Environment.TickCount64 >= nextUpdate)
                {
                    output.Flush();
                    long now = Environment.TickCount64;
                    progress.Report(new CanCaptureStats(frames, total, overflows,
                        (total - lastTotal) * 1000.0 / Math.Max(1, now - lastUpdate), (now - lastFrame) / 1000.0));
                    lastTotal = total; lastUpdate = now; nextUpdate = now + 500;
                }
            }
        }
        output.Flush();
        progress.Report(new CanCaptureStats(frames, total, overflows, 0, (Environment.TickCount64 - lastFrame) / 1000.0));
    }
}