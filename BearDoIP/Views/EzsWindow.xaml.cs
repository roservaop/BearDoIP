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

/// <summary>EZS: tester prezent, sesiune extinsa, seed, derivare cheie, sendKey. Seed 8 -> cheie scurta, seed 32 -> cheie 64.</summary>
public partial class EzsWindow : Window
{
    private const int Req = 0x607;
    private const int Resp = 0x587;

    private readonly DiagContext _ctx;
    private readonly ConcurrentQueue<(int id, byte[] d)> _rx = new();
    private CancellationTokenSource? _ezsCts;
    private CancellationTokenSource? _recCts;
    private StreamWriter? _sess;
    private readonly object _fileLock = new();
    private bool _unlocked;
    private readonly SemaphoreSlim _bus = new(1, 1);
    private volatile bool _burst;

    public EzsWindow(DiagContext ctx)
    {
        InitializeComponent();
        _ctx = ctx;
        Closed += (_, _) => Off();
    }

    private static string NrcText(byte nrc) => nrc switch
    {
        0x11 => "serviciu nesuportat",
        0x13 => "lungime gresita",
        0x22 => "conditii incorecte",
        0x24 => "secventa de cereri gresita",
        0x35 => "cheie invalida",
        0x36 => "prea multe incercari",
        0x37 => "timp de asteptare neexpirat",
        0x78 => "in lucru",
        0x7E => "sesiune gresita",
        0x7F => "serviciu indisponibil in sesiunea activa",
        _ => $"NRC 0x{nrc:X2}"
    };

    // Cadrul primit incepe cu PCI: 0x03 7F 27 13. Deci 7F e pe f[1], NRC-ul pe f[3].
    private static bool IsNrc(byte[] f) => f.Length > 1 && f[1] == 0x7F;
    private static bool IsPending(byte[] f) => f.Length > 3 && f[1] == 0x7F && f[3] == 0x78;
    private static byte NrcOf(byte[] f) => f.Length > 3 ? f[3] : (byte)0;

    private void Append(string s)
    {
        if (!Dispatcher.CheckAccess()) { _ = Dispatcher.InvokeAsync(() => Append(s)); return; }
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

    /// <summary>Trimite un cadru. Implicit: Single Frame UDS cu PCI de lungime. raw = cadru deja formatat (FF/CF/FC).</summary>
    private async Task TxAsync(DiagSession s, int id, byte[] data, int delayMs = 12, bool raw = false)
    {
        byte[] frame;
        if (raw || data.Length >= 8)
        {
            frame = Pad8(data);
        }
        else
        {
            frame = new byte[8];
            frame[0] = (byte)data.Length;
            data.CopyTo(frame, 1);
            for (var i = 1 + data.Length; i < 8; i++) frame[i] = 0x55;
        }

        var line = $"0x{id:X3} {HexUtil.Of(frame)}";
        ToFile($"TX {line}");
        var lines = CanFrames.Parse(line);
        await _bus.WaitAsync();
        try { await CanFrames.SendAsync(s, lines, id, delayMs, _ => { }, CancellationToken.None); }
        finally { _bus.Release(); }
    }

    /// <summary>Cadru brut cu lungimea exacta din captura, fara umplere cu 55. Pentru 4AF/4AE/2C0/4D3/4BD/50B.</summary>
    private async Task RawAsync(DiagSession s, int id, string hex)
    {
        var line = $"0x{id:X3} {hex}";
        ToFile($"TX {line}");
        var lines = CanFrames.Parse(line);
        await _bus.WaitAsync();
        try { await CanFrames.SendAsync(s, lines, id, 0, _ => { }, CancellationToken.None); }
        finally { _bus.Release(); }
    }

    /// <summary>
    /// Umple coada _rx. Daca inregistratorul ruleaza, el e singurul care citeste canalul,
    /// deci aici doar asteptam ca sa nu avem doua MonitorRaw simultane care isi fura cadrele.
    /// </summary>
    private async Task CollectAsync(DiagSession s, int ms, CancellationToken ct)
    {
        if (_recCts != null) { await Task.Delay(ms, ct); return; }
        await _bus.WaitAsync(ct);
        try
        {
            await s.RunAsync(u => u.MonitorRaw((id, d) =>
            {
                ToFile($"RX 0x{id:X3} {HexUtil.Of(d)}");
                _rx.Enqueue((id, d));
            }, ms, ct), ct);
        }
        catch (OperationCanceledException) { throw; }
        catch { }
        finally { _bus.Release(); }
    }

    private async Task<byte[]?> WaitFrameAsync(DiagSession s, int id, int timeoutMs, CancellationToken ct, bool skipTp = true)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < until)
        {
            while (_rx.TryDequeue(out var f))
            {
                if (f.id != id) continue;
                if (skipTp && f.d.Length >= 2 && f.d[1] == 0x7E) continue;
                return f.d;
            }
            await CollectAsync(s, 60, ct);
        }
        while (_rx.TryDequeue(out var f))
        {
            if (f.id != id) continue;
            if (skipTp && f.d.Length >= 2 && f.d[1] == 0x7E) continue;
            return f.d;
        }
        return null;
    }

    private void StartKeepAlive(DiagSession s, CancellationToken ct)
    {
        StartRecorder(s);
        _ = Task.Run(async () =>
        {
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    await Task.Delay(2000, ct);
                    if (_burst) continue;
                    await TxAsync(s, Req, new byte[] { 0x3E, 0x00 });
                }
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
            catch (Exception ex) { _ = Dispatcher.InvokeAsync(() => Append("Mentinere: " + ex.Message)); }
        }, ct);
    }

    private async Task LinkAsync(DiagSession s, CancellationToken ct)
    {
        for (var i = 1; i <= 3; i++)
        {
            _rx.Clear();
            await TxAsync(s, Req, new byte[] { 0x3E, 0x00 });
            var f = await WaitFrameAsync(s, Resp, 800, ct, skipTp: false);
            if (f != null && f.Length > 1 && f[1] == 0x7E)
            {
                Append("Legatura confirmata: EZS raspunde la tester prezent.");
                return;
            }
            Append($"Fara raspuns la tester prezent (incercarea {i}/3).");
        }
        Append("EZS nu raspunde nici la 3E 00. Verifica profilul 11-bit, contactul si cablarea.");
    }

    private async Task<bool> SessionAsync(DiagSession s, CancellationToken ct)
    {
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            _rx.Clear();
            await TxAsync(s, Req, new byte[] { 0x10, 0x03 });
            var f = await WaitFrameAsync(s, Resp, 2000, ct);

            while (f != null && IsPending(f))
                f = await WaitFrameAsync(s, Resp, 3000, ct);

            if (f == null)
            {
                Append($"Fara raspuns la 10 03 (incercarea {attempt}/5).");
                continue;
            }
            if (f.Length > 1 && f[1] == 0x50)
            {
                Append("Sesiune extinsa acceptata: " + HexUtil.Of(f));
                return true;
            }
            if (IsNrc(f))
            {
                var nrc = NrcOf(f);
                Append($"Sesiune refuzata: {HexUtil.Of(f)} ({NrcText(nrc)})");
                if (nrc is 0x7F or 0x7E or 0x24) continue;
                return false;
            }
        }
        return false;
    }

    private async Task ProbeAsync(DiagSession s, CancellationToken ct)
    {
        Append("Caut cine raspunde in 0x600-0x6FF.");
        var gasit = 0;
        for (var id = 0x600; id <= 0x6FF; id++)
        {
            if (ct.IsCancellationRequested) return;
            _rx.Clear();
            try
            {
                var lines = CanFrames.Parse($"0x{id:X3} 02 3E 00 55 55 55 55 55");
                await CanFrames.SendAsync(s, lines, id, 0, _ => { }, ct);
            }
            catch (Exception ex) { Append($"TX 0x{id:X3}: {ex.Message}"); }
            await CollectAsync(s, 40, ct);
            while (_rx.TryDequeue(out var f))
            {
                if (f.d.Length > 1 && f.d[1] == 0x7E)
                {
                    Append($"Raspuns de la 0x{f.id:X3}: {HexUtil.Of(f.d)}");
                    gasit++;
                }
            }
        }
        Append(gasit == 0 ? "Nimeni nu a raspuns in 0x600-0x6FF." : $"Gasit {gasit} raspunsuri.");
    }

    private async Task<byte[]?> SeedAsync(DiagSession s, CancellationToken ct)
    {
        _rx.Clear();
        await TxAsync(s, Req, new byte[] { 0x27, 0x39 });
        var f = await WaitFrameAsync(s, Resp, 3000, ct);

        while (f != null && IsPending(f))
            f = await WaitFrameAsync(s, Resp, 5000, ct);

        if (f == null) { Append("Fara raspuns la 27 39."); return null; }
        if (IsNrc(f))
        {
            Append($"Seed refuzat: {HexUtil.Of(f)} ({NrcText(NrcOf(f))})");
            return null;
        }

        if ((f[0] & 0xF0) == 0x00)
        {
            var len = f[0] & 0x0F;
            if (f.Length < 1 + len) { Append("Cadru scurt: " + HexUtil.Of(f)); return null; }
            var sf = f[1..(1 + len)];
            if (sf.Length < 2 || sf[0] != 0x67 || sf[1] != 0x39) { Append("Raspuns neasteptat: " + HexUtil.Of(f)); return null; }
            return sf[2..];
        }

        if ((f[0] & 0xF0) == 0x10)
        {
            var total = ((f[0] & 0x0F) << 8) | f[1];
            var buf = new List<byte>(total);
            buf.AddRange(f[2..Math.Min(f.Length, 8)]);
            await TxAsync(s, Req, new byte[] { 0x30, 0x08, 0x14 }, 12, raw: true);

            var expect = 1;
            var until = DateTime.UtcNow.AddSeconds(6);
            while (buf.Count < total && DateTime.UtcNow < until)
            {
                var cf = await WaitFrameAsync(s, Resp, 1500, ct);
                if (cf == null) break;
                if ((cf[0] & 0xF0) != 0x20) continue;
                if ((cf[0] & 0x0F) != (expect & 0x0F)) continue;
                expect++;
                buf.AddRange(cf[1..]);
                if (expect % 8 == 0) await TxAsync(s, Req, new byte[] { 0x30, 0x08, 0x14 }, 12, raw: true);
            }

            if (buf.Count < total) { Append($"Seed incomplet: {buf.Count}/{total} octeti."); return null; }
            var data = buf.Take(total).ToArray();
            if (data.Length < 2 || data[0] != 0x67 || data[1] != 0x39) { Append("Cadru seed invalid."); return null; }
            return data[2..];
        }

        Append("Raspuns neasteptat: " + HexUtil.Of(f));
        return null;
    }

    /// <summary>0 = acceptat, altfel NRC; 0xFF = fara raspuns. Un singur buffer pentru 27 3A + cheie.</summary>
    private async Task<byte> KeyAsync(DiagSession s, byte[] key, CancellationToken ct)
    {
        _rx.Clear();
        var total = 2 + key.Length;
        var msg = new byte[total];
        msg[0] = 0x27;
        msg[1] = 0x3A;
        Array.Copy(key, 0, msg, 2, key.Length);

        var head = new byte[8];
        head[0] = (byte)(0x10 | ((total >> 8) & 0x0F));
        head[1] = (byte)(total & 0xFF);
        Array.Copy(msg, 0, head, 2, 6);
        await TxAsync(s, Req, head, 12, raw: true);

        var fc = await WaitFrameAsync(s, Resp, 2500, ct);
        if (fc != null && IsNrc(fc))
        {
            var nrc0 = NrcOf(fc);
            Append($"sendKey refuzat inainte de transfer: {HexUtil.Of(fc)} ({NrcText(nrc0)})");
            return nrc0;
        }
        if (fc == null || fc[0] != 0x30)
        {
            Append($"Fara FlowControl de la EZS ({(fc == null ? "timeout" : HexUtil.Of(fc))}).");
            return 0xFF;
        }

        var blockSize = fc[1];
        var stmin = fc[2] <= 0x7F ? Math.Max((int)fc[2], 8) : 0x7F;
        Append($"FlowControl: block {blockSize}, STmin {stmin} ms, cheie {key.Length} octeti");

        var offset = 6;
        var seq = 1;
        while (offset < total)
        {
            var limit = blockSize == 0 ? 8 : blockSize;
            for (var i = 0; i < limit && offset < total; i++)
            {
                var n = Math.Min(7, total - offset);
                var chunk = new byte[1 + n];
                chunk[0] = (byte)(0x20 | (seq & 0x0F));
                Array.Copy(msg, offset, chunk, 1, n);
                await TxAsync(s, Req, chunk, stmin, raw: true);
                offset += n;
                seq++;
            }
            if (offset < total && blockSize != 0)
            {
                var next = await WaitFrameAsync(s, Resp, 2500, ct);
                if (next == null || next[0] != 0x30) { Append("FlowControl lipsa la continuare."); return 0xFF; }
            }
        }

        var until = DateTime.UtcNow.AddSeconds(15);
        var nextTp = DateTime.UtcNow.AddMilliseconds(1500);
        while (DateTime.UtcNow < until)
        {
            var f = await WaitFrameAsync(s, Resp, 1000, ct);

            if (DateTime.UtcNow >= nextTp)
            {
                nextTp = DateTime.UtcNow.AddMilliseconds(1500);
                await TxAsync(s, Req, new byte[] { 0x3E, 0x00 });
            }

            if (f == null) continue;
            if (f[0] == 0x30) continue;
            if (IsPending(f))
            {
                Append("EZS verifica semnatura...");
                nextTp = DateTime.UtcNow.AddMilliseconds(1500);
                await TxAsync(s, Req, new byte[] { 0x3E, 0x00 });
                continue;
            }
            if (f.Length > 2 && f[1] == 0x67 && f[2] == 0x3A) return 0x00;
            if (IsNrc(f))
            {
                var nrc = NrcOf(f);
                Append($"Cheie refuzata: {HexUtil.Of(f)} ({NrcText(nrc)})");
                return nrc;
            }
        }
        Append("Fara confirmare la cheie.");
        return 0xFF;
    }

    private async void On_Click(object sender, RoutedEventArgs e)
    {
        if (_ezsCts != null) return;
        if (_ctx.Session is not { } s) { Append("Neconectat — conecteaza-te in fereastra principala."); return; }

        _ezsCts = new CancellationTokenSource();
        var ct = _ezsCts.Token;
        BtnOn.IsEnabled = false;
        BtnOff.IsEnabled = true;
        LblStatus.Text = "Deschid sesiune...";
        LblStatus.FontSize = 12;
        LblStatus.FontWeight = System.Windows.FontWeights.Normal;
        LblStatus.Foreground = System.Windows.Media.Brushes.Gray;
        TxtSeed.Text = string.Empty;
        TxtKey.Text = string.Empty;

        try
        {
            Directory.CreateDirectory(DataFiles.Recordings);
            _sess = new StreamWriter(Path.Combine(DataFiles.Recordings, $"ezs_{DateTime.Now:yyyyMMdd_HHmmss}.csv"), true)
            { AutoFlush = true };
            _sess.WriteLine("# BearDoIP sesiune EZS " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));

            if (!await SessionAsync(s, ct))
            {
                await LinkAsync(s, ct);
                await ProbeAsync(s, ct);
                Off();
                return;
            }

            var unlocked = false;
            var lenIdx = 0;
            var variant = 0;
            var lastLen = 0;

            for (var round = 1; round <= 6 && !unlocked; round++)
            {
                var seed = await SeedAsync(s, ct);
                if (seed is not { Length: 8 or 32 }) { Append($"Seed invalid ({(seed?.Length ?? 0)} octeti)."); break; }

                if (seed.Length != lastLen) { lastLen = seed.Length; lenIdx = 0; variant = 0; }

                TxtSeed.Text = HexUtil.Of(seed);
                Append($"Seed primit de la EZS ({seed.Length} octeti): " + HexUtil.Of(seed));

                var key = seed.Length == 32
                    ? SeedKey.Compute(seed)
                    : SeedKey.ForLength(seed, SeedKey.ShortLengths[lenIdx], variant);

                var asteptat = seed.Length == 32 ? 64 : SeedKey.ShortLengths[lenIdx];
                if (key.Length != asteptat) { Append($"Cheie necalculata (lungime {key.Length}, astept {asteptat})."); break; }

                TxtKey.Text = HexUtil.Of(key);
                Append($"Cheie derivata ({key.Length} octeti, lungime {lenIdx + 1}/{SeedKey.ShortLengths.Length}, umplere {variant}): " + HexUtil.Of(key));

                var nrc = await KeyAsync(s, key, ct);
                if (nrc == 0x00) { unlocked = true; break; }
                if (nrc == 0x36) { Append("Prea multe incercari — ia contactul si reporneste."); break; }
                if (nrc == 0x37) { Append("Astept 10 s pentru time delay."); await Task.Delay(10000, ct); }

                if (seed.Length == 8)
                {
                    if (nrc == 0x13 && lenIdx < SeedKey.ShortLengths.Length - 1)
                    {
                        lenIdx++;
                        variant = 0;
                        Append($"Lungime refuzata — trec la {SeedKey.ShortLengths[lenIdx]} octeti.");
                    }
                    else if (nrc == 0x35 && variant < 2)
                    {
                        variant++;
                        Append($"Umplere refuzata — reiau cu varianta {variant}.");
                    }
                }
            }

            if (!unlocked) { Off(); return; }

            _unlocked = true;
            LblStatus.Text = "EZS DEBLOCAT — sesiune activa";
            LblStatus.FontSize = 15;
            LblStatus.FontWeight = System.Windows.FontWeights.SemiBold;
            LblStatus.Foreground = System.Windows.Media.Brushes.MediumSeaGreen;
            Append("EZS DEBLOCAT. Mentin sesiunea cu tester prezent la 2 s. Inregistratorul e pornit.");
            _ctx.Log("EZS: DEBLOCAT — tester prezent activ");

            StartKeepAlive(s, ct);
        }
        catch (Exception ex) { Append("EZS: " + ex.Message); Off(); }
    }

    private void Off_Click(object sender, RoutedEventArgs e) => Off();

    private void Off()
    {
        var cts = _ezsCts;
        _ezsCts = null;
        _unlocked = false;
        _burst = false;
        StopRecorder();
        if (cts != null) { try { cts.Cancel(); } catch { } }
        lock (_fileLock) { try { _sess?.Dispose(); } catch { } _sess = null; }
        BtnOn.IsEnabled = true;
        BtnOff.IsEnabled = false;
        LblStatus.Text = "Sesiune EZS inchisa";
        LblStatus.FontSize = 12;
        LblStatus.FontWeight = System.Windows.FontWeights.Normal;
        LblStatus.Foreground = System.Windows.Media.Brushes.Gray;
        _ctx.Log("EZS: sesiune oprita");
    }

    private async void Seed_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx.Session is not { } s) { Append("Neconectat."); return; }
        var seed = await SeedAsync(s, CancellationToken.None);
        if (seed is not { Length: 8 or 32 }) { Append($"Seed invalid ({(seed?.Length ?? 0)} octeti)."); return; }
        TxtSeed.Text = HexUtil.Of(seed);
        Append($"Seed primit de la EZS ({seed.Length} octeti): " + HexUtil.Of(seed));
        var key = seed.Length == 32 ? SeedKey.Compute(seed) : SeedKey.ComputeShort(seed);
        TxtKey.Text = HexUtil.Of(key);
        TxtKeyOut.Text = HexUtil.Of(key);
        Append($"Cheie derivata ({key.Length} octeti): " + HexUtil.Of(key));
    }

    private async void Key_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx.Session is not { } s) { Append("Neconectat."); return; }
        byte[] key;
        try { key = HexUtil.Parse(TxtKey.Text); }
        catch (FormatException ex) { Append(ex.Message); return; }
        if (key.Length is not (8 or 16 or 64)) { Append($"Cheia are {key.Length} octeti, trebuie 8, 16 sau 64."); return; }
        var nrc = await KeyAsync(s, key, CancellationToken.None);
        if (nrc == 0x00) Append("Cheie acceptata (67 3A).");
    }

    private void Calc_Click(object sender, RoutedEventArgs e)
    {
        byte[] seed;
        try { seed = HexUtil.Parse(TxtSeedIn.Text); }
        catch (FormatException ex) { TxtKeyOut.Text = ex.Message; return; }
        if (seed.Length is not (8 or 32)) { TxtKeyOut.Text = $"Seed de {seed.Length} octeti — astept 8 sau 32."; return; }
        var key = seed.Length == 32 ? SeedKey.Compute(seed) : SeedKey.ComputeShort(seed);
        TxtKeyOut.Text = HexUtil.Of(key);
        TxtKey.Text = HexUtil.Of(key);
    }

    private void Load_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        { Filter = "Fisiere CAN (*.csv;*.txt;*.log)|*.csv;*.txt;*.log|Toate (*.*)|*.*" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            TxtBatch.Text = File.ReadAllText(dlg.FileName);
            var parsed = CanFrames.Parse(TxtBatch.Text);
            Append($"Fisier: {Path.GetFileName(dlg.FileName)} — {parsed.Count} linii, {parsed.Count(p => p.Error == null)} valide.");
        }
        catch (Exception ex) { Append("Citire: " + ex.Message); }
    }

    private async void Batch_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx.Session is not { } s) { Append("Neconectat."); return; }
        if (!_unlocked) { Append("Sesiunea nu e deblocata — apasa Conectare directa la EZS."); return; }
        StartRecorder(s);
        var linii = TxtBatch.Text.Split('\n');
        var implicitMs = int.TryParse(TxtDelay.Text, out var d) ? Math.Max(0, d) : 30;
        BtnBatch.IsEnabled = false;
        var trimise = 0;
        var esuate = 0;
        try
        {
            Append($"— lot: {linii.Length} linii, pauza implicita {implicitMs} ms —");
            foreach (var brut in linii)
            {
                var linie = brut.Trim();
                if (linie.Length == 0) continue;

                if (linie[0] == '@')
                {
                    if (int.TryParse(linie[1..], out var pauza)) await Task.Delay(Math.Max(0, pauza));
                    continue;
                }

                var cap = linie.Split(' ', 2)[0];
                int id;
                try
                {
                    id = Convert.ToInt32(cap.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? cap[2..] : cap, 16);
                }
                catch { esuate++; Append($"✗ {linie} — ID invalid"); continue; }

                var cadre = CanFrames.Parse(linie);
                if (cadre.Count == 0 || cadre[0].Error != null) { esuate++; Append($"✗ {linie} — {cadre.FirstOrDefault()?.Error}"); continue; }

                try
                {
                    await _bus.WaitAsync();
                    try
                    {
                        await Task.Run(async () => await CanFrames.SendAsync(s, cadre, id, 0,
                            t => ToFile("TX " + t), CancellationToken.None));
                    }
                    finally { _bus.Release(); }
                    trimise++;
                    Append($"→ {linie}");
                }
                catch (Exception ex) { esuate++; Append($"✗ {linie} — {ex.Message}"); continue; }

                _rx.Clear();
                await CollectAsync(s, 20, CancellationToken.None);
                while (_rx.TryDequeue(out var f))
                    Append($"   RX 0x{f.id:X3} {HexUtil.Of(f.d)}");

                await Task.Delay(implicitMs);
            }
            Append($"— lot terminat: {trimise} trimise, {esuate} esuate —");
        }
        catch (Exception ex) { Append("Lot: " + ex.Message); }
        finally { BtnBatch.IsEnabled = true; }
    }

    private void Lock_Click(object sender, RoutedEventArgs e) => _ = DoorBurstAsync("INCHIDERE", 0x08);

    private void Unlock_Click(object sender, RoutedEventArgs e) => _ = DoorBurstAsync("DESCUIERE", 0x07);

    /// <summary>Comanda de actionare ca la Xentry: IO control D004, apoi tren 4AF+2C0 cu octetul 2 din traficul viu.</summary>
    private async Task DoorBurstAsync(string name, byte dir)
    {
        if (_ctx.Session is not { } s) { Append("Neconectat."); return; }
        if (!_unlocked) { Append("Sesiunea nu e deblocata — apasa Conectare directa la EZS."); return; }
        if (_burst) { Append("Trenul anterior inca ruleaza."); return; }

        _burst = true;
        StartRecorder(s);
        BtnLock.IsEnabled = BtnUnlock.IsEnabled = false;
        var ct = CancellationToken.None;
        var trimise = 0;
        try
        {
            Append($"— {name}: 2F D0 04 03 01 00 —");
            await TxAsync(s, Req, new byte[] { 0x2F, 0xD0, 0x04, 0x03, 0x01, 0x00 });
            await Task.Delay(150);
            while (_rx.TryDequeue(out var f0))
                if (f0.id == Resp) Append($"   RX 0x{f0.id:X3} {HexUtil.Of(f0.d)}");

            var b2 = (byte)0x55;
            var pana = DateTime.UtcNow.AddMilliseconds(1000);
            while (DateTime.UtcNow < pana)
            {
                var gasit = false;
                while (_rx.TryDequeue(out var f1))
                    if (f1.id == 0x2C0 && f1.d.Length > 2) { b2 = f1.d[2]; gasit = true; }
                if (gasit) break;
                await Task.Delay(60, ct);
            }
            Append($"— {name}: 40 perechi 4AF+2C0, octet 2 viu = {b2:X2} —");

            var ultimulTp = DateTime.UtcNow;
            for (var i = 0; i < 40; i++)
            {
                while (_rx.TryDequeue(out var f2))
                    if (f2.id == 0x2C0 && f2.d.Length > 2) b2 = f2.d[2];

                var txt = $"0x04AF 0F 05 00 3F\n0x02C0 00 80 {b2:X2} {dir:X2} {(i % 7):X2} 00 00 00";
                if (i % 6 == 5) txt += "\n0x04D3 55 00 00 00 00 00 00 00";

                try
                {
                    await _bus.WaitAsync(ct);
                    try
                    {
                        var cadre = CanFrames.Parse(txt);
                        await Task.Run(async () => await CanFrames.SendAsync(s, cadre, Req, 15,
                            t => ToFile("TX " + t), ct));
                        trimise++;
                        _ = Dispatcher.InvokeAsync(() => Append($"→ 4AF + 2C0 {b2:X2} {dir:X2} {(i % 7):X2}"));
                    }
                    finally { _bus.Release(); }
                }
                catch (Exception ex) { Append($"   perechea {i + 1}: {ex.Message}"); }

                if ((DateTime.UtcNow - ultimulTp).TotalMilliseconds > 2000)
                {
                    ultimulTp = DateTime.UtcNow;
                    try { await TxAsync(s, Req, new byte[] { 0x3E, 0x00 }); } catch { }
                }

                await Task.Delay(350);
            }
            Append($"— {name}: terminat, {trimise}/40 perechi trimise —");
        }
        catch (Exception ex) { Append("Eroare: " + ex.Message); }
        finally { _burst = false; BtnLock.IsEnabled = BtnUnlock.IsEnabled = true; }
    }

    private async Task RunSeqAsync(string name, string seq)
    {
        if (_ctx.Session is not { } s) { Append("Neconectat."); return; }
        BtnLock.IsEnabled = BtnUnlock.IsEnabled = false;
        try
        {
            var lines = CanFrames.Parse(seq);
            Append($"— {name}: {lines.Count} cadre —");
            var (sent, failed) = await CanFrames.SendAsync(s, lines, Req, 30, Append, CancellationToken.None);
            Append($"— {name}: {sent} trimise, {failed} esuate —");
        }
        catch (Exception ex) { Append("Eroare: " + ex.Message); }
        finally { BtnLock.IsEnabled = BtnUnlock.IsEnabled = true; }
    }

    private void Monitor_Click(object sender, RoutedEventArgs e)
    {
        if (_recCts != null)
        {
            StopRecorder();
            Append("— monitor oprit —");
            return;
        }
        if (_ctx.Session is not { } s) { Append("Neconectat."); return; }
        StartRecorder(s);
        Append("— monitor pornit: se scrie in log si in CSV —");
    }

    /// <summary>Singurul cititor al canalului cat timp ruleaza. Alimenteaza _rx si CSV-ul, filtreaza doar afisarea.</summary>
    private void StartRecorder(DiagSession s)
    {
        if (_recCts != null) return;
        var cts = new CancellationTokenSource();
        _recCts = cts;
        var ct = cts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    await _bus.WaitAsync(ct);
                    try
                    {
                        await s.RunAsync(u => u.MonitorRaw((id, d) =>
                        {
                            if (_rx.Count > 4000) _rx.TryDequeue(out _);
                            _rx.Enqueue((id, d));
                            ToFile($"RX 0x{id:X3} {HexUtil.Of(d)}");
                            if (id is 0x2C0 or 0x4AF or 0x4AE or 0x4D3 or 0x4BD or 0x50B or 0x30B or 0x587 or 0x607)
                                _ = Dispatcher.InvokeAsync(() => Append($"   RX 0x{id:X3} {HexUtil.Of(d)}"));
                        }, 150, ct), ct);
                    }
                    finally { _bus.Release(); }
                }
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
            catch (Exception ex)
            {
                _ = Dispatcher.InvokeAsync(() =>
                {
                    Append("Monitor: " + ex.Message);
                    if (ReferenceEquals(_recCts, cts)) _recCts = null;
                });
            }
            finally { cts.Dispose(); }
        }, ct);
    }

    private void StopRecorder()
    {
        var c = _recCts;
        _recCts = null;
        if (c != null) { try { c.Cancel(); } catch { } }
    }

    private void Clear_Click(object sender, RoutedEventArgs e) => TxtLog.Clear();
}
