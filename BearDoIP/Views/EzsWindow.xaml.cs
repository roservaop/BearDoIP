using System.IO;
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
    private CancellationTokenSource? _ezsCts;
    private MonitorWindow? _monWin;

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
        TxtLog.AppendText($"{DateTime.Now:HH:mm:ss}  {s}\n");
        TxtLog.ScrollToEnd();
    }

    private async Task<byte[]?> SendUds(DiagSession s, byte[] req, string label)
    {
        Append($"→ {label}: {HexUtil.Of(req)}");
        var r = await s.RunAsync(u => { u.Select(0x607); return u.Send(req); });
        var text = r.NoResponse ? "fără răspuns" : r.ToHex();
        Append($"← {text}");
        _ctx.Log($"{label}: {HexUtil.Of(req)} → {text}");
        return r.NoResponse ? null : r.Raw;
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
            var ses = await SendUds(s, new byte[] { 0x10, 0x03 }, "sesiune extinsă");
            if (ses is not { Length: > 0 } || ses[0] != 0x50) { Append("Sesiune refuzată."); Off(); return; }

            var seed = await SendUds(s, new byte[] { 0x27, 0x39 }, "cerere seed");
            if (seed is not { Length: >= 3 } || seed[0] != 0x67) { Append("Seed nu a venit."); Off(); return; }

            var raw = seed[2..];
            TxtSeed.Text = HexUtil.Of(raw);
            var key = SeedKey.Compute(raw);
            if (key.Length == 0) { Append($"Seed de {raw.Length} octeți — aștept 32."); Off(); return; }
            TxtKey.Text = HexUtil.Of(key);

            var req = new byte[2 + key.Length];
            req[0] = 0x27; req[1] = 0x3A;
            key.CopyTo(req, 2);
            var kr = await SendUds(s, req, "trimitere cheie");
            if (kr is not { Length: > 0 } || kr[0] != 0x67) { Append("Cheie respinsă."); Off(); return; }

            LblStatus.Text = "CONECTAT — EZS deblocat, sesiune activă";
            LblStatus.Foreground = System.Windows.Media.Brushes.MediumSeaGreen;
            Append("CONECTAT. Mențin sesiunea la 2 s.");
            _ctx.Log("EZS: CONECTAT — deblocat, mențin sesiunea la 2 s");

            _ = Task.Run(async () =>
            {
                try
                {
                    while (!ct.IsCancellationRequested)
                    {
                        await Task.Delay(2000, ct);
                        await s.RunAsync(u => { u.Select(0x607); return u.Send(new byte[] { 0x3E, 0x00 }); });
                    }
                }
                catch (OperationCanceledException) { }
                catch (ObjectDisposedException) { }
                catch (Exception ex) { Dispatcher.InvokeAsync(() => Append("Menținere: " + ex.Message)); }
            }, ct);
        }
        catch (Exception ex) { Append("EZS: " + ex.Message); Off(); }
    }

    private void Off_Click(object sender, RoutedEventArgs e) => Off();

    private void Off()
    {
        var cts = _ezsCts;
        _ezsCts = null;
        if (cts != null) { try { cts.Cancel(); } catch { } }
        BtnOn.IsEnabled = true;
        BtnOff.IsEnabled = false;
        LblStatus.Text = "Sesiune EZS închisă";
        LblStatus.Foreground = System.Windows.Media.Brushes.Gray;
        _ctx.Log("EZS: sesiune oprită");
    }

    private async void Seed_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx.Session is not { } s) { Append("Neconectat."); return; }
        try
        {
            await SendUds(s, new byte[] { 0x10, 0x03 }, "sesiune");
            var seed = await SendUds(s, new byte[] { 0x27, 0x39 }, "cerere seed");
            if (seed is not { Length: >= 3 } || seed[0] != 0x67) { Append("Seed nu a venit."); return; }
            var raw = seed[2..];
            TxtSeed.Text = HexUtil.Of(raw);
            var key = SeedKey.Compute(raw);
            if (key.Length == 0) { Append($"Seed de {raw.Length} octeți — aștept 32."); return; }
            TxtKeyOut.Text = HexUtil.Of(key);
            TxtKey.Text = HexUtil.Of(key);
        }
        catch (Exception ex) { Append("Seed: " + ex.Message); }
    }

    private async void Key_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx.Session is not { } s) { Append("Neconectat."); return; }
        byte[] key;
        try { key = HexUtil.Parse(TxtKey.Text); }
        catch (FormatException ex) { Append(ex.Message); return; }
        if (key.Length == 0) { Append("Cheia e goală."); return; }
        var req = new byte[2 + key.Length];
        req[0] = 0x27; req[1] = 0x3A;
        key.CopyTo(req, 2);
        try { await SendUds(s, req, "trimitere cheie"); }
        catch (Exception ex) { Append("Cheie: " + ex.Message); }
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
            if (ChkRec.IsChecked == true) EnsureMonitor().StartAll();
            await SendUds(s, new byte[] { 0x10, 0x03 }, "sesiune 10 03");

            if (ChkSec.IsChecked == true)
            {
                var seed = await SendUds(s, new byte[] { 0x27, 0x39 }, "cerere seed");
                if (seed is { Length: >= 3 } && seed[0] == 0x67)
                {
                    var raw = seed[2..];
                    TxtSeed.Text = HexUtil.Of(raw);
                    var key = SeedKey.Compute(raw);
                    if (key.Length == 0) { Append("Seed invalid."); return; }
                    TxtKey.Text = HexUtil.Of(key);
                    var req = new byte[2 + key.Length];
                    req[0] = 0x27; req[1] = 0x3A;
                    key.CopyTo(req, 2);
                    await SendUds(s, req, "trimitere cheie");
                }
            }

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
