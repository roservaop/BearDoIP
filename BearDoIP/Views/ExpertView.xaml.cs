using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BearDoIP.Core;
using BearDoIP.Modules;
using BearDoIP.Uds;

namespace BearDoIP.Views;

/// <summary>Consolă UDS brută, sesiune EZS și injecție de cadre.</summary>
public partial class ExpertView : UserControl, IFeatureView
{
    private static readonly HashSet<byte> WriteServices = new()
    {
        0x2E, 0x2F, 0x31, 0x11, 0x14, 0x27, 0x28, 0x85, 0x34, 0x35, 0x36, 0x37, 0x3D, 0x04,
    };

    private readonly DiagContext _ctx;
    private string? _monFile;
    private MonitorWindow? _monWin;
    private CancellationTokenSource? _ezsCts;

    public ExpertView(DiagContext ctx)
    {
        InitializeComponent();
        _ctx = ctx;
        _ctx.TraceLine += line =>
        {
            if (!Dispatcher.CheckAccess()) { Dispatcher.InvokeAsync(() => OnTrace(line)); return; }
            OnTrace(line);
        };
        _ctx.PropertyChanged += (_, _) => BtnSend.IsEnabled = _ctx.Session != null;
    }

    public void OnShown()
    {
        CmbEcu.Items.Clear();
        foreach (var e in _ctx.EcusOrDefault()) CmbEcu.Items.Add(e);
        BtnSend.IsEnabled = _ctx.Session != null;
        _ctx.Log(SeedKey.SelfTest() ? "SeedKey: autotest OK" : "SeedKey: AUTOTEST PICAT");
    }

    private void OnTrace(string line)
    {
        if (ChkTrace.IsChecked == true) Append("  · " + line);
    }

    private void Append(string s)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.InvokeAsync(() => Append(s)); return; }
        if (TxtOut.Text.Length > 300_000) TxtOut.Text = TxtOut.Text[^150_000..];
        TxtOut.AppendText(s + "\n");
        TxtOut.ScrollToEnd();
    }

    private void CmbEcu_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CmbEcu.SelectedItem is EcuInfo ecu) TxtAddr.Text = ecu.AddressText;
    }

    private void Quick_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Content is string s)
        {
            TxtReq.Text = s;
            Send_Click(sender, e);
        }
    }

    private void TxtReq_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Send_Click(sender, e);
    }

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx.Session is not { } s) { Append("Neconectat."); return; }
        var addr = HexUtil.ParseAddr(TxtAddr.Text);
        if (addr < 0) { Append("Adresă invalidă (ex: 0x10, 0x7E8 sau 0x7E0/0x7E8)."); return; }
        byte[] req;
        try { req = HexUtil.Parse(TxtReq.Text); }
        catch (FormatException ex) { Append(ex.Message); return; }
        if (req.Length == 0) return;

        if (WriteServices.Contains(req[0]) &&
            MessageBox.Show($"Cererea {HexUtil.Of(req)} poate modifica starea calculatorului 0x{addr:X2}.\nContinui?",
                "Consolă expert", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        BtnSend.IsEnabled = false;
        try
        {
            Append($"→ [{addr:X}] {HexUtil.Of(req)}");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var r = await s.RunAsync(u => { u.Select(addr); return u.Send(req); });
            var ms = sw.ElapsedMilliseconds;
            if (r.NoResponse) Append($"← fără răspuns ({ms} ms)");
            else
            {
                Append($"← {r.ToHex()}   ({ms} ms)  {(r.Positive ? "pozitiv" : r.Describe())}");
                if (r.Positive && r.Raw.Length > 3 && r.Raw[0] == 0x62)
                    Append("   text: " + HexUtil.TextOrHex(r.Raw[3..]));
            }
        }
        catch (Exception ex) { Append("Eroare: " + ex.Message); }
        finally { BtnSend.IsEnabled = _ctx.Session != null; }
    }

    private async void SendEzs_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx.Session is not { } s) { Append("Neconectat."); return; }
        byte[] req;
        try { req = HexUtil.Parse(TxtReq.Text); }
        catch (FormatException ex) { Append(ex.Message); return; }
        if (req.Length == 0) return;
        try { await SendUds(s, req, "cerere EZS"); }
        catch (Exception ex) { Append("EZS: " + ex.Message); }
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
            _ctx.Log($"Seed {raw.Length} octeți → cheie {key.Length} octeți");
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

    private async void EzsOn_Click(object sender, RoutedEventArgs e)
    {
        if (_ezsCts != null) return;
        if (_ctx.Session is not { } s) { Append("Neconectat."); return; }
        _ezsCts = new CancellationTokenSource();
        var ct = _ezsCts.Token;
        BtnEzsOn.IsEnabled = false;
        BtnEzsOff.IsEnabled = true;
        LblEzs.Text = "Deschid sesiune…";
        try
        {
            var ses = await SendUds(s, new byte[] { 0x10, 0x03 }, "sesiune extinsă");
            if (ses is not { Length: > 0 } || ses[0] != 0x50) { Append("Sesiune refuzată."); EzsOff(); return; }

            var seed = await SendUds(s, new byte[] { 0x27, 0x39 }, "cerere seed");
            if (seed is not { Length: >= 3 } || seed[0] != 0x67) { Append("Seed nu a venit."); EzsOff(); return; }

            var raw = seed[2..];
            TxtSeed.Text = HexUtil.Of(raw);
            var key = SeedKey.Compute(raw);
            if (key.Length == 0) { Append($"Seed de {raw.Length} octeți — aștept 32."); EzsOff(); return; }
            TxtKey.Text = HexUtil.Of(key);

            var req = new byte[2 + key.Length];
            req[0] = 0x27; req[1] = 0x3A;
            key.CopyTo(req, 2);
            var kr = await SendUds(s, req, "trimitere cheie");
            if (kr is not { Length: > 0 } || kr[0] != 0x67) { Append("Cheie respinsă."); EzsOff(); return; }

            LblEzs.Text = "EZS deblocat — sesiune ținută deschisă";
            _ctx.Log("EZS: deblocat, mențin sesiunea la 2 s");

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
                catch (Exception ex)
                {
                    Dispatcher.InvokeAsync(() => { Append("Menținere: " + ex.Message); _ctx.Log("Menținere sesiune: " + ex.Message); });
                }
            }, ct);
        }
        catch (Exception ex) { Append("EZS: " + ex.Message); EzsOff(); }
    }

    private void EzsOff_Click(object sender, RoutedEventArgs e) => EzsOff();

    private void EzsOff()
    {
        var cts = _ezsCts;
        _ezsCts = null;
        if (cts != null) { try { cts.Cancel(); } catch { } }
        BtnEzsOn.IsEnabled = true;
        BtnEzsOff.IsEnabled = false;
        LblEzs.Text = "Sesiune EZS închisă";
        _ctx.Log("EZS: sesiune oprită");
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

    private void Record_Click(object sender, RoutedEventArgs e)
    {
        if (_monFile != null) { _monFile = null; BtnRec.Content = "Înregistrează"; Append("— înregistrare oprită —"); return; }
        var dlg = new Microsoft.Win32.SaveFileDialog
        { Filter = "CSV (*.csv)|*.csv|Text (*.txt)|*.txt", FileName = $"can_{DateTime.Now:yyyyMMdd_HHmmss}.csv" };
        if (dlg.ShowDialog() != true) return;
        _monFile = dlg.FileName;
        BtnRec.Content = "Oprește înregistrarea";
        Append("— înregistrez în " + _monFile + " —");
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
            Append($"Fișier încărcat: {Path.GetFileName(dlg.FileName)} — {parsed.Count} linii, {parsed.Count(p => p.Error == null)} valide.");
        }
        catch (Exception ex) { Append("Citire: " + ex.Message); }
    }

    private async void Batch_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx.Session is not { } s) { Append("Neconectat."); return; }
        var addr = HexUtil.ParseAddr(TxtAddr.Text);
        if (addr < 0) { Append("Adresă invalidă."); return; }
        var lines = CanFrames.Parse(TxtBatch.Text);
        if (lines.Count == 0) { Append("Nimic de trimis."); return; }
        var bad = lines.Count(l => l.Error != null);
        if (bad > 2 && MessageBox.Show($"{bad} linii invalide vor fi sărite. Continui?",
                "Lot", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        var delay = int.TryParse(TxtDelay.Text, out var d) ? Math.Max(0, d) : 30;
        BtnBatch.IsEnabled = false;
        try
        {
            Append($"— lot: {lines.Count} linii —");
            _ctx.Log($"Lot: {lines.Count} linii");
            var (sent, failed) = await CanFrames.SendAsync(s, lines, addr, delay, Append, CancellationToken.None);
            Append($"— lot terminat: {sent} reușite, {failed} eșuate —");
            _ctx.Log($"Lot: {sent} reușite, {failed} eșuate");
        }
        catch (Exception ex) { Append("Lot: " + ex.Message); }
        finally { BtnBatch.IsEnabled = true; }
    }

    private const string LockSeq =
        "0x04AF 0F 05 00 3F\n0x04D3 55 00 00 00 00 00 00 00\n0x02C0 00 80 65 09 02 00 00 00\n0x0607 02 3E 00";

    private const string UnlockSeq =
        "0x04AF 0F 05 00 3F\n0x04D3 FF 00 00 00 00 00 00 00\n0x02C0 00 80 59 09 04 00 00 00\n0x0607 02 3E 00";

    private async void Lock_Click(object sender, RoutedEventArgs e) => await RunSeqAsync("ÎNCHIDERE", LockSeq);

    private async void Unlock_Click(object sender, RoutedEventArgs e) => await RunSeqAsync("DESCUIERE", UnlockSeq);

    private async Task RunSeqAsync(string name, string seq)
    {
        if (_ctx.Session is not { } s) { Append("Neconectat."); _ctx.Log($"Comandă {name}: neconectat"); return; }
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
                    if (key.Length == 0) { Append($"Seed de {raw.Length} octeți — aștept 32."); return; }
                    TxtKey.Text = HexUtil.Of(key);
                    var req = new byte[2 + key.Length];
                    req[0] = 0x27; req[1] = 0x3A;
                    key.CopyTo(req, 2);
                    await SendUds(s, req, "trimitere cheie");
                }
                else Append("Securitate cerută, dar seed-ul nu a venit — continu fără.");
            }

            var lines = CanFrames.Parse(seq);
            Append($"— comandă {name}: {lines.Count} cadre —");
            _ctx.Log($"Comandă {name}: trimit {lines.Count} cadre");
            var (sent, failed) = await CanFrames.SendAsync(s, lines, 0x607, 30, Append, CancellationToken.None);
            Append($"— {name} terminat: {sent} trimise, {failed} eșuate —");
            _ctx.Log($"{name}: {sent} trimise, {failed} eșuate");
        }
        catch (Exception ex) { Append("Eroare: " + ex.Message); _ctx.Log($"{name} eroare: {ex.Message}"); }
        finally { BtnLock.IsEnabled = BtnUnlock.IsEnabled = true; }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var lines = _ctx.Session?.Traffic.Snapshot();
        if (lines == null || lines.Length == 0) { Append("Trace gol (conectează-te și comunică întâi)."); return; }
        Directory.CreateDirectory(DataFiles.Recordings);
        var file = Path.Combine(DataFiles.Recordings, $"trace_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
        File.WriteAllLines(file, lines);
        Append($"Trace salvat ({lines.Length} linii): {file}");
        _ctx.Log("Trace salvat: " + file);
    }

    private void Clear_Click(object sender, RoutedEventArgs e) => TxtOut.Clear();
}
