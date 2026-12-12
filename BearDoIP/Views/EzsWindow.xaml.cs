using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using BearDoIP.Core;
using BearDoIP.Modules;
using BearDoIP.Uds;

namespace BearDoIP.Views;

public partial class EzsWindow : Window
{
    private readonly DiagContext _ctx;
    private readonly ConcurrentQueue<(int id, byte[] d)> _rx = new();
    private CancellationTokenSource? _ezsCts;
    private MonitorWindow? _monWin;
    private StreamWriter? _sess;
    private readonly object _fileLock = new();

    public EzsWindow(DiagContext ctx)
    {
        InitializeComponent();
        _ctx = ctx;
        Closed += (_, _) => Off();
        Append(SeedKey.SelfTest() ? "SeedKey: autotest OK" : "SeedKey: AUTOTEST PICAT");
    }

    private void Append(string s)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.InvokeAsync(() => Append(s)); return; }
        if (TxtLog.Text.Length > 400_000) TxtLog.Text = TxtLog.Text[^200_000..];
        TxtLog.AppendText($"{DateTime.Now:HH:mm:ss.fff}  {s}\n");
        TxtLog.ScrollToEnd();
    }

    private void ToFile(string s)
    {
        var w = _sess;
        if (w == null) return;
        lock (_fileLock) { try { w.WriteLine($"{DateTime.Now:HH:mm:ss.fff};{s}"); } catch { } }
    }

    private static byte[] Pad8(byte[] d)
    {
        if (d.Length >= 8) return d;
        var p = new byte[8];
        d.CopyTo(p, 0);
        for (int i = d.Length; i < 8; i++) p[i] = 0x55;
        return p;
    }

    private async Task TxAsync(DiagSession s, uint id, byte[] data, int delayMs = 12)
    {
        var line = $"0x{id:X3} {HexUtil.Of(Pad8(data))}";
        ToFile($"TX {line}");
        var lines = CanFrames.Parse(line);
        await CanFrames.SendAsync(s, lines, 0x607, delayMs, _ => { }, CancellationToken.None);
    }

    private async Task<byte[]?> WaitFrameAsync(int id, int timeoutMs, CancellationToken ct)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < until)
        {
            while (_rx.TryDequeue(out var f))
            {
                if (f.id == id && !(f.d.Length >= 2 && f.d[1] == 0x7E)) return f.d;
            }
            await Task.Delay(8, ct);
        }
        return null;
    }

   private void StartRx(DiagSession s, CancellationToken ct)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    await s.RunAsync(u => u.MonitorRaw((id, d) =>
                    {
                        ToFile($"RX 0x{id:X3} {HexUtil.Of(d)}");
                        _rx.Enqueue((id, d));
                    }, 80, ct), ct);
                    await Task.Delay(20, ct);
                }
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
            catch (Exception ex) { Dispatcher.InvokeAsync(() => Append("Ascultare: " + ex.Message)); }
        }, ct);
    }
    private void StartKeepAlive(DiagSession s, CancellationToken ct)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    await Task.Delay(2000, ct);
                    await TxAsync(s, 0x607, new byte[] { 0x3E, 0x00 });
                }
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
            catch (Exception ex) { Dispatcher.InvokeAsync(() => Append("Menținere: " + ex.Message)); }
        }, ct);
    }

private async Task<bool> SessionAsync(DiagSession s, CancellationToken ct)
    {
        for (int attempt = 1; attempt <= 2; attempt++)
        {
            _rx.Clear();
            await TxAsync(s, 0x607, new byte[] { 0x10, 0x03 });
            var f = await WaitFrameAsync(0x587, 4000, ct);
            if (f == null) { Append($"Fără răspuns la 10 03 (încercarea {attempt})."); continue; }
            if (f.Length > 1 && f[1] == 0x50) { Append($"Sesiune acceptată: {HexUtil.Of(f)}"); return true; }
            Append($"Sesiune refuzată: {HexUtil.Of(f)}");
            return false;
        }
        return false;
    }

    private async Task<byte[]?> SeedAsync(DiagSession s, CancellationToken ct)
    {
        _rx.Clear();
        await TxAsync(s, 0x607, new byte[] { 0x27, 0x39 });
        var f = await WaitFrameAsync(0x587, 3000, ct);

        while (f != null && f[0] == 0x7F && f.Length > 2 && f[2] == 0x78)
            f = await WaitFrameAsync(0x587, 5000, ct);

        if (f == null) { Append("Fără răspuns la 27 39."); return null; }
        if (f[0] == 0x7F) { Append($"Seed refuzat: {HexUtil.Of(f)}"); return null; }

        if ((f[0] & 0xF0) == 0x00)
        {
            var len = f[0] & 0x0F;
            var sf = f[1..(1 + len)];
            if (sf[0] != 0x67) return null;
            return sf[2..];
        }

        if ((f[0] & 0xF0) == 0x10)
        {
            var total = ((f[0] & 0x0F) << 8) | f[1];
            var buf = new List<byte>(total);
            buf.AddRange(f[2..Math.Min(f.Length, 8)]);
            await TxAsync(s, 0x607, new byte[] { 0x30, 0x08, 0x14 });

            var expect = 1;
            var until = DateTime.UtcNow.AddSeconds(6);
            while (buf.Count < total && DateTime.UtcNow < until)
            {
                var cf = await WaitFrameAsync(0x587, 2000, ct);
                if (cf == null) break;
                if ((cf[0] & 0xF0) != 0x20) continue;
                if ((cf[0] & 0x0F) != (expect & 0x0F)) continue;
                expect++;
                buf.AddRange(cf[1..]);
                if (expect % 8 == 0) await TxAsync(s, 0x607, new byte[] { 0x30, 0x08, 0x14 });
            }

            if (buf.Count < total) { Append($"Seed incomplet: {buf.Count}/{total} octeți."); return null; }
            var data = buf.Take(total).ToArray();
            if (data[0] != 0x67) return null;
            return data[2..];
        }

        Append($"Răspuns neașteptat: {HexUtil.Of(f)}");
        return null;
    }

    private async Task<bool> KeyAsync(DiagSession s, byte[] key, CancellationToken ct)
    {
        _rx.Clear();
        var head = new byte[8];
        head[0] = 0x10; head[1] = 0x42; head[2] = 0x27; head[3] = 0x3A;
        key[..4].CopyTo(head, 4);
        await TxAsync(s, 0x607, head);

        var fc = await WaitFrameAsync(0x587, 2500, ct);
        if (fc == null || fc[0] != 0x30)
        {
            Append($"Fără FlowControl de la EZS ({(fc == null ? "timeout" : HexUtil.Of(fc))}).");
            return false;
        }

        var blockSize = fc[1];
        var stmin = fc[2] <= 0x7F ? Math.Max((int)fc[2], 8) : 0x7F;
        Append($"FlowControl: block {blockSize}, STmin {stmin} ms");

        var sent = 0;
        var seq = 1;
        while (sent < 8)
        {
            var limit = blockSize == 0 ? 8 - sent : Math.Min(blockSize, 8 - sent);
            for (int i = 0; i < limit; i++)
            {
                var chunk = new byte[8];
                chunk[0] = (byte)(0x20 | (seq & 0x0F));
                key.Skip(4 + sent * 7).Take(7).ToArray().CopyTo(chunk, 1);
                await TxAsync(s, 0x607, chunk, stmin);
                sent++;
                seq++;
            }
            if (sent < 8 && blockSize != 0)
            {
                var next = await WaitFrameAsync(0x587, 2500, ct);
                if (next == null || next[0] != 0x30) { Append("FlowControl lipsă la continuare."); return false; }
            }
        }

        var last = new byte[8];
        last[0] = (byte)(0x20 | (seq & 0x0F));
        key.Skip(60).Take(4).ToArray().CopyTo(last, 1);
        await TxAsync(s, 0x607, last, stmin);

        var until = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < until)
        {
            var f = await WaitFrameAsync(0x587, 2000, ct);
            if (f == null) continue;
            if (f[0] == 0x30) continue;
            if (f[0] == 0x7F && f.Length > 2 && f[2] == 0x78) { Append("EZS verifică semnătura…"); continue; }
            if (f.Length > 2 && f[1] == 0x67 && f[2] == 0x3A) return true;
            if (f[0] == 0x7F) { Append($"Cheie refuzată: {HexUtil.Of(f)}"); return false; }
        }
        Append("Fără confirmare la cheie.");
        return false;
    }

    private async void On_Click(object sender, RoutedEventArgs e)
    {
        if (_ezsCts != null) return;
        if (_ctx.Session is not { } s) { Append("Neconectat — conectează-te în fereastra principală."); return; }

        _ezsCts = new CancellationTokenSource();
        var ct = _ezsCts.Token;
        BtnOn.IsEnabled = false;
        BtnOff.IsEnabled = true;
        LblStatus.Text = "Deschid sesiune…";
        LblStatus.Foreground = System.Windows.Media.Brushes.Gray;

        try
        {
            Directory.CreateDirectory(DataFiles.Recordings);
            _sess = new StreamWriter(Path.Combine(DataFiles.Recordings, $"ezs_{DateTime.Now:yyyyMMdd_HHmmss}.csv"), true)
            { AutoFlush = true };
            _sess.WriteLine("# BearDoIP sesiune EZS " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));

            StartRx(s, ct);

            if (!await SessionAsync(s, ct)) { Off(); return; }
            StartKeepAlive(s, ct);

            var seed = await SeedAsync(s, ct);
            if (seed is not { Length: 32 }) { Append($"Seed invalid ({(seed?.Length ?? 0)} octeți)."); Off(); return; }
            TxtSeed.Text = HexUtil.Of(seed);

            var key = SeedKey.Compute(seed);
            if (key.Length != 64) { Append("Cheie necalculată — autotestul algoritmului a picat."); Off(); return; }
            TxtKey.Text = HexUtil.Of(key);

            if (!await KeyAsync(s, key, ct)) { Off(); return; }

            LblStatus.Text = "EZS DEBLOCAT — sesiune activă";
            LblStatus.FontSize = 15;
            LblStatus.FontWeight = System.Windows.FontWeights.SemiBold;
            LblStatus.Foreground = System.Windows.Media.Brushes.MediumSeaGreen;
            Append("EZS DEBLOCAT. Sesiunea rămâne activă cu tester prezent la 2 s.");
            _ctx.Log("EZS: DEBLOCAT — tester prezent activ");
        }
        catch (Exception ex) { Append("EZS: " + ex.Message); Off(); }
    }

    private void Off_Click(object sender, RoutedEventArgs e) => Off();

    private void Off()
    {
        var cts = _ezsCts;
        _ezsCts = null;
        if (cts != null) { try { cts.Cancel(); } catch { } }
        lock (_fileLock) { try { _sess?.Dispose(); } catch { } _sess = null; }
        BtnOn.IsEnabled = true;
        BtnOff.IsEnabled = false;
        LblStatus.Text = "Sesiune EZS închisă";
        LblStatus.FontSize = 12;
        LblStatus.FontWeight = System.Windows.FontWeights.Normal;
        LblStatus.Foreground = System.Windows.Media.Brushes.Gray;
        _ctx.Log("EZS: sesiune oprită");
    }

    private async void Seed_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx.Session is not { } s) { Append("Neconectat."); return; }
        var seed = await SeedAsync(s, CancellationToken.None);
        if (seed is not { Length: 32 }) { Append("Seed invalid."); return; }
        TxtSeed.Text = HexUtil.Of(seed);
        var key = SeedKey.Compute(seed);
        TxtKey.Text = HexUtil.Of(key);
        TxtKeyOut.Text = HexUtil.Of(key);
    }

    private async void Key_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx.Session is not { } s) { Append("Neconectat."); return; }
        byte[] key;
        try { key = HexUtil.Parse(TxtKey.Text); }
        catch (FormatException ex) { Append(ex.Message); return; }
        if (key.Length != 64) { Append($"Cheia are {key.Length} octeți, trebuie 64."); return; }
        await KeyAsync(s, key, CancellationToken.None);
    }

    private void Calc_Click(object sender, RoutedEventArgs e)
    {
        byte[] seed;
        try { seed = HexUtil.Parse(TxtSeedIn.Text); }
        catch (FormatException ex) { TxtKeyOut.Text = ex.Message; return; }
        if (seed.Length != 32) { TxtKeyOut.Text = $"Seed de {seed.Length} octeți — aștept 32."; return; }
        var key = SeedKey.Compute(seed);
        TxtKeyOut.Text = HexUtil.Of(key);
        TxtKey.Text = HexUtil.Of(key);
    }

    private void Load_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        { Filter = "Fișiere CAN (*.csv;*.txt;*.log)|*.csv;*.txt;*.log|Toate (*.*)|*.*" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            TxtBatch.Text = File.ReadAllText(dlg.FileName);
            var parsed = CanFrames.Parse(TxtBatch.Text);
            Append($"Fișier: {Path.GetFileName(dlg.FileName)} — {parsed.Count} linii, {parsed.Count(p => p.Error == null)} valide.");
        }
        catch (Exception ex) { Append("Citire: " + ex.Message); }
    }

    private async void Batch_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx.Session is not { } s) { Append("Neconectat."); return; }
        var lines = CanFrames.Parse(TxtBatch.Text);
        if (lines.Count == 0) { Append("Nimic de trimis."); return; }
        var delay = int.TryParse(TxtDelay.Text, out var d) ? Math.Max(0, d) : 30;
        BtnBatch.IsEnabled = false;
        try
        {
            Append($"— lot: {lines.Count} linii —");
            var (sent, failed) = await CanFrames.SendAsync(s, lines, 0x607, delay, Append, CancellationToken.None);
            Append($"— lot terminat: {sent} trimise, {failed} eșuate —");
        }
        catch (Exception ex) { Append("Lot: " + ex.Message); }
        finally { BtnBatch.IsEnabled = true; }
    }

    private void Lock_Click(object sender, RoutedEventArgs e) => _ = RunSeqAsync("ÎNCHIDERE",
        "0x04AF 0F 05 00 3F\n0x04D3 55 00 00 00 00 00 00 00\n0x02C0 00 80 65 09 02 00 00 00\n0x0607 02 3E 00");

    private void Unlock_Click(object sender, RoutedEventArgs e) => _ = RunSeqAsync("DESCUIERE",
        "0x04AF 0F 05 00 3F\n0x04D3 FF 00 00 00 00 00 00 00\n0x02C0 00 80 59 09 04 00 00 00\n0x0607 02 3E 00");

    private async Task RunSeqAsync(string name, string seq)
    {
        if (_ctx.Session is not { } s) { Append("Neconectat."); return; }
        BtnLock.IsEnabled = BtnUnlock.IsEnabled = false;
        try
        {
            var lines = CanFrames.Parse(seq);
            Append($"— {name}: {lines.Count} cadre —");
            var (sent, failed) = await CanFrames.SendAsync(s, lines, 0x607, 30, Append, CancellationToken.None);
            Append($"— {name}: {sent} trimise, {failed} eșuate —");
        }
        catch (Exception ex) { Append("Eroare: " + ex.Message); }
        finally { BtnLock.IsEnabled = BtnUnlock.IsEnabled = true; }
    }

    private void Monitor_Click(object sender, RoutedEventArgs e) => EnsureMonitor();

    private MonitorWindow EnsureMonitor()
    {
        if (_monWin != null) { _monWin.Activate(); return _monWin; }
        _monWin = new MonitorWindow(_ctx);
        _monWin.Closed += (_, _) => _monWin = null;
        _monWin.Show();
        return _monWin;
    }

    private void Clear_Click(object sender, RoutedEventArgs e) => TxtLog.Clear();
}
