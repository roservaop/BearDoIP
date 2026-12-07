using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BearDoIP.Core;
using BearDoIP.Modules;
using BearDoIP.Uds;

namespace BearDoIP.Views;

/// <summary>Raw UDS console + full trace. The tool for turning OEM data into validated procedures.</summary>
public partial class ExpertView : UserControl, IFeatureView
{
    private static readonly HashSet<byte> WriteServices = new()
    {
        0x2E, 0x2F, 0x31, 0x11, 0x14, 0x27, 0x28, 0x85, 0x34, 0x35, 0x36, 0x37, 0x3D, 0x04,
    };

    private readonly DiagContext _ctx;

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

    private void CsvViewer_Click(object sender,RoutedEventArgs e)
    {
        var w=new CanCsvViewerWindow();
        if(Window.GetWindow(this) is { } owner) w.Owner=owner;
        w.ShowDialog();
    }

    private void Sequence_Click(object sender, RoutedEventArgs e)
    {
        var w=new UdsSequenceWindow(_ctx);
        if(Window.GetWindow(this) is { } owner) w.Owner=owner;
        w.ShowDialog();
    }

    private void Capture_Click(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is not MainWindow owner) return;
        if (_ctx.Session == null && !owner.BtnConnect.IsEnabled)
        {
            MessageBox.Show(owner, "Așteaptă finalizarea conexiunii.", "Înregistrare CAN");
            return;
        }
        try { new CanCaptureWindow(_ctx.Session) { Owner = owner }.ShowDialog(); }
        catch (Exception ex) { Append("Captură CAN: " + ex.Message); }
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

    private void Append(string s)
    {
        if (TxtOut.Text.Length > 300_000) TxtOut.Text = TxtOut.Text[^150_000..];
        TxtOut.AppendText(s + "\n");
        TxtOut.ScrollToEnd();
    }
}
