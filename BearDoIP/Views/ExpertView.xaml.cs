using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BearDoIP.Core;
using BearDoIP.Modules;
using BearDoIP.Uds;
using System.IO;

namespace BearDoIP.Views;

/// <summary>Raw UDS console + full trace. The tool for turning OEM data into validated procedures.</summary>
public partial class ExpertView : UserControl, IFeatureView
{
    private static readonly HashSet<byte> WriteServices = new()
    {
        0x2E, 0x2F, 0x31, 0x11, 0x14, 0x27, 0x28, 0x85, 0x34, 0x35, 0x36, 0x37, 0x3D, 0x04,
    };

    private readonly DiagContext _ctx;
    private CancellationTokenSource? _monCts;
    private string? _monFile;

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
    }

    private void OnTrace(string line)
    {
        if (ChkTrace.IsChecked == true) Append("  · " + line);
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
        if (bad > 0 && MessageBox.Show($"{bad} linii invalide vor fi sărite. Continui?",
                "Lot", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        var delay = int.TryParse(TxtDelay.Text, out var d) ? Math.Max(0, d) : 100;
        BtnBatch.IsEnabled = false;
        try
        {
            Append($"— lot: {lines.Count} linii —");
            var (sent, failed) = await CanFrames.SendAsync(s, lines, addr, delay, Append, CancellationToken.None);
            Append($"— lot terminat: {sent} reușite, {failed} eșuate —");
        }
        catch (Exception ex) { Append("Lot: " + ex.Message); }
        finally { BtnBatch.IsEnabled = true; }
    }

    private void Monitor_Click(object sender, RoutedEventArgs e)
    {
        if (_monCts != null) { _monCts.Cancel(); return; }
        if (_ctx.Session is not { } s) { Append("Neconectat."); return; }
        _monCts = new CancellationTokenSource();
        BtnMon.Content = "Oprește monitorul";
        Append("— monitor CAN pornit —");
        var ct = _monCts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    await s.RunAsync(u => u.MonitorRaw(OnFrame, 300, ct), ct);
                    await Task.Delay(50, ct);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Dispatcher.InvokeAsync(() => Append("Monitor: " + ex.Message)); }
            finally { Dispatcher.InvokeAsync(MonitorStopped); }
        });
    }

    private void MonitorStopped()
    {
        if (_monCts == null) return;
        _monCts.Dispose();
        _monCts = null;
        BtnMon.Content = "Monitor CAN";
        Append("— monitor oprit —");
    }

    private void OnFrame(int id, byte[] d)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff}  RX  {id:X3}  {HexUtil.Of(d)}";
        Dispatcher.InvokeAsync(() =>
        {
            Append(line);
            if (_monFile != null) { try { File.AppendAllText(_monFile, line + "\n"); } catch { } }
        });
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
    private void Append(string s)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.InvokeAsync(() => Append(s)); return; }
        if (TxtOut.Text.Length > 300_000) TxtOut.Text = TxtOut.Text[^150_000..];
        TxtOut.AppendText(s + "\n");
        TxtOut.ScrollToEnd();
    }
}
