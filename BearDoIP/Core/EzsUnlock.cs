using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BearDoIP.Modules;
using BearDoIP.Uds;

namespace BearDoIP.Core;

/// <summary>
/// Sesiune extinsă + deblocare 27 39 / 27 3A pe EZS, cu ISO-TP explicit pe cadre brute:
/// FF cu lungime, FlowControl 30 08 14, CF numerotate, 7F 27 78 tratat ca pending.
/// </summary>
public static class EzsUnlock
{
    private const byte Pad = 0x55;

    private static byte[] Pad8(byte[] d)
    {
        if (d.Length >= 8) return d;
        var p = new byte[8];
        d.CopyTo(p, 0);
        for (var i = d.Length; i < 8; i++) p[i] = Pad;
        return p;
    }

    public static async Task TxAsync(DiagSession s, int id, byte[] data, int delayMs, CancellationToken ct)
    {
        var lines = CanFrames.Parse($"0x{id:X3} {HexUtil.Of(Pad8(data))}");
        await CanFrames.SendAsync(s, lines, id, delayMs, _ => { }, ct);
    }

    public static Task TesterPresentAsync(DiagSession s, int reqId, CancellationToken ct)
        => TxAsync(s, reqId, new byte[] { 0x3E, 0x00 }, 0, ct);

    private static async Task CollectAsync(DiagSession s, ConcurrentQueue<(int id, byte[] d)> rx, int ms, CancellationToken ct)
    {
        try { await s.RunAsync(u => u.MonitorRaw((id, d) => rx.Enqueue((id, d)), ms, ct), ct); }
        catch (OperationCanceledException) { throw; }
        catch { }
    }

    private static async Task<byte[]?> WaitAsync(DiagSession s, ConcurrentQueue<(int id, byte[] d)> rx,
        int id, int timeoutMs, CancellationToken ct)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < until)
        {
            while (rx.TryDequeue(out var f))
                if (f.id == id && !(f.d.Length >= 2 && f.d[1] == 0x7E)) return f.d;
            await CollectAsync(s, rx, 120, ct);
        }
        return null;
    }

    private static async Task<bool> SessionAsync(DiagSession s, int req, int resp,
        ConcurrentQueue<(int id, byte[] d)> rx, Action<string> log, CancellationToken ct)
    {
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            rx.Clear();
            await TxAsync(s, req, new byte[] { 0x10, 0x03 }, 12, ct);
            var f = await WaitAsync(s, rx, resp, 3000, ct);
            if (f == null) { log($"Fără răspuns la 10 03 (încercarea {attempt})."); continue; }
            if (f.Length > 1 && f[1] == 0x50) { log("Sesiune extinsă acceptată: " + HexUtil.Of(f)); return true; }
            log("Sesiune refuzată: " + HexUtil.Of(f));
            return false;
        }
        return false;
    }

    private static async Task<byte[]?> SeedAsync(DiagSession s, int req, int resp,
        ConcurrentQueue<(int id, byte[] d)> rx, Action<string> log, CancellationToken ct)
    {
        rx.Clear();
        await TxAsync(s, req, new byte[] { 0x27, 0x39 }, 12, ct);
        var f = await WaitAsync(s, rx, resp, 3000, ct);

        while (f != null && f[0] == 0x7F && f.Length > 2 && f[2] == 0x78)
            f = await WaitAsync(s, rx, resp, 5000, ct);

        if (f == null) { log("Fără răspuns la 27 39."); return null; }
        if (f[0] == 0x7F) { log("Seed refuzat: " + HexUtil.Of(f)); return null; }

        if ((f[0] & 0xF0) == 0x00)
        {
            var len = f[0] & 0x0F;
            if (len < 3 || f.Length < 1 + len) return null;
            var sf = f[1..(1 + len)];
            if (sf[0] != 0x67) return null;
            return sf[2..];
        }

        if ((f[0] & 0xF0) == 0x10)
        {
            var total = ((f[0] & 0x0F) << 8) | f[1];
            var buf = new List<byte>(total);
            buf.AddRange(f[2..Math.Min(f.Length, 8)]);
            await TxAsync(s, req, new byte[] { 0x30, 0x08, 0x14 }, 12, ct);

            var expect = 1;
            var until = DateTime.UtcNow.AddSeconds(6);
            while (buf.Count < total && DateTime.UtcNow < until)
            {
                var cf = await WaitAsync(s, rx, resp, 1500, ct);
                if (cf == null) break;
                if ((cf[0] & 0xF0) != 0x20) continue;
                if ((cf[0] & 0x0F) != (expect & 0x0F)) continue;
                expect++;
                buf.AddRange(cf[1..]);
                if (expect % 8 == 0) await TxAsync(s, req, new byte[] { 0x30, 0x08, 0x14 }, 12, ct);
            }

            if (buf.Count < total) { log($"Seed incomplet: {buf.Count}/{total} octeți."); return null; }
            var data = buf.Take(total).ToArray();
            if (data[0] != 0x67) return null;
            return data[2..];
        }

        log("Răspuns neașteptat: " + HexUtil.Of(f));
        return null;
    }

    private static async Task<bool> KeyAsync(DiagSession s, int req, int resp,
        ConcurrentQueue<(int id, byte[] d)> rx, byte[] key, Action<string> log, CancellationToken ct)
    {
        rx.Clear();
        var head = new byte[8];
        head[0] = 0x10; head[1] = 0x42; head[2] = 0x27; head[3] = 0x3A;
        key[..4].CopyTo(head, 4);
        await TxAsync(s, req, head, 12, ct);

        var fc = await WaitAsync(s, rx, resp, 2500, ct);
        if (fc == null || fc[0] != 0x30)
        {
            log($"Fără FlowControl de la ECU ({(fc == null ? "timeout" : HexUtil.Of(fc))}).");
            return false;
        }

        var blockSize = fc[1];
        var stmin = fc[2] <= 0x7F ? Math.Max((int)fc[2], 8) : 0x7F;
        log($"FlowControl: block {blockSize}, STmin {stmin} ms");

        var sent = 0;
        var seq = 1;
        while (sent < 8)
        {
            var limit = blockSize == 0 ? 8 - sent : Math.Min(blockSize, 8 - sent);
            for (var i = 0; i < limit; i++)
            {
                var chunk = new byte[8];
                chunk[0] = (byte)(0x20 | (seq & 0x0F));
                key.Skip(4 + sent * 7).Take(7).ToArray().CopyTo(chunk, 1);
                await TxAsync(s, req, chunk, stmin, ct);
                sent++;
                seq++;
            }
            if (sent < 8 && blockSize != 0)
            {
                var next = await WaitAsync(s, rx, resp, 2500, ct);
                if (next == null || next[0] != 0x30) { log("FlowControl lipsă la continuare."); return false; }
            }
        }

        var last = new byte[8];
        last[0] = (byte)(0x20 | (seq & 0x0F));
        key.Skip(60).Take(4).ToArray().CopyTo(last, 1);
        await TxAsync(s, req, last, stmin, ct);

        var until = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < until)
        {
            var f = await WaitAsync(s, rx, resp, 1500, ct);
            if (f == null) continue;
            if (f[0] == 0x30) continue;
            if (f[0] == 0x7F && f.Length > 2 && f[2] == 0x78) { log("ECU verifică semnătura…"); continue; }
            if (f.Length > 2 && f[1] == 0x67 && f[2] == 0x3A) return true;
            if (f[0] == 0x7F) { log("Cheie refuzată: " + HexUtil.Of(f)); return false; }
        }
        log("Fără confirmare la cheie.");
        return false;
    }

    /// <summary>Sesiune extinsă + seed + cheie calculată + confirmare. Întoarce true doar la 67 3A.</summary>
    public static async Task<bool> RunAsync(DiagSession s, int req, int resp, Action<string> log, CancellationToken ct)
    {
        var rx = new ConcurrentQueue<(int id, byte[] d)>();
        if (!await SessionAsync(s, req, resp, rx, log, ct)) return false;

        var seed = await SeedAsync(s, req, resp, rx, log, ct);
        if (seed is not { Length: 32 }) { log($"Seed invalid ({(seed?.Length ?? 0)} octeți)."); return false; }
        log("Seed: " + HexUtil.Of(seed));

        var key = SeedKey.Compute(seed);
        if (key.Length != 64) { log("Cheie necalculată — algoritmul a refuzat seed-ul."); return false; }
        log("Cheie: " + HexUtil.Of(key));

        return await KeyAsync(s, req, resp, rx, key, log, ct);
    }
}
