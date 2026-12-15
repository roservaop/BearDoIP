using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using BearDoIP.Core;
using BearDoIP.Modules;

namespace BearDoIP.Views;

public partial class LiveView : UserControl, IFeatureView
{
    private readonly DiagContext _ctx;
    private readonly ObservableCollection<LiveParam> _params = new();
    private readonly ICollectionView _view;
    private CancellationTokenSource? _cts;
    private int _loadedEcu = -1;

    public LiveView(DiagContext ctx)
    {
        InitializeComponent();
        _ctx = ctx;
        _view = CollectionViewSource.GetDefaultView(_params);
        _view.Filter = o =>
        {
            var f = TxtFilter.Text.Trim();
            return f.Length == 0 || (o is LiveParam p && p.Name.Contains(f, StringComparison.OrdinalIgnoreCase));
        };
        GridLive.ItemsSource = _view;
        _ctx.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DiagContext.Session) && _ctx.Session == null) _cts?.Cancel();
            Refresh();
        };
    }

    public void OnShown()
    {
        var prevAddr = (CmbEcu.SelectedItem as EcuInfo)?.Address;
        CmbEcu.Items.Clear();
        foreach (var e in _ctx.EcusOrDefault()) CmbEcu.Items.Add(e);
        var again = CmbEcu.Items.OfType<EcuInfo>().FirstOrDefault(e => e.Address == prevAddr);
        CmbEcu.SelectedItem = again ?? (CmbEcu.Items.Count > 0 ? CmbEcu.Items[0] : null);
        Refresh();
    }

    private bool Running => _cts != null;

    private void Refresh()
    {
        var c = _ctx.Session != null;
        BtnLoad.IsEnabled = c && !Running;
        CmbEcu.IsEnabled = !Running;
        BtnStart.IsEnabled = c && !Running && _params.Count > 0;
        BtnStop.IsEnabled = Running;
        ChkRecord.IsEnabled = !Running;
        if (!c && _params.Count == 0) TxtRate.Text = "Neconectat.";
    }

    private void Filter_Changed(object sender, TextChangedEventArgs e) => _view?.Refresh();

    private async void Load_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx.Session is not { } s || CmbEcu.SelectedItem is not EcuInfo ecu) return;
        BtnLoad.IsEnabled = false;
        TxtRate.Text = "Caut parametrii disponibili…";
        try
        {
            _ctx.LiveDefs.Reload();
            var list = await s.RunAsync(u => LiveCatalog.Discover(u, _ctx, ecu.Address));
            _params.Clear();
            foreach (var p in list) _params.Add(p);
            _loadedEcu = ecu.Address;
            // Pre-select the classics so "Start" shows something useful immediately.
            foreach (var p in _params.Where(p => p.Obd != null && p.Obd.Pid is 0x0C or 0x0D or 0x05 or 0x42 or 0x0B))
                p.Selected = true;
            TxtRate.Text = list.Count == 0
                ? "Calculatorul nu oferă PID-uri OBD; adaugă DID-uri OEM în Documents\\BearDoIP\\valori."
                : $"{list.Count} parametri disponibili ({list.Count(p => p.Source == LiveSource.Oem)} OEM).";
            foreach (var err in _ctx.LiveDefs.LoadErrors) _ctx.Log("Valori OEM: " + err);
        }
        catch (Exception ex) { _ctx.Log("Valori reale: " + ex.Message); TxtRate.Text = "Eroare."; }
        finally { Refresh(); }
    }
private void AddDid_Click(object sender, RoutedEventArgs e)
    {
        var txt = TxtDid.Text.Trim().Replace("0x", "").Replace("0X", "");
        if (!int.TryParse(txt, System.Globalization.NumberStyles.HexNumber, null, out var did) || did <= 0 || did > 0xFFFF)
        {
            TxtRate.Text = "DID invalid — scrie în hex, ex. F190.";
            return;
        }
        if (_params.Any(p => p.Did == did && p.Source == LiveSource.Oem))
        {
            TxtRate.Text = $"DID {did:X4} este deja în listă.";
            return;
        }
        _params.Add(new LiveParam
        {
            Name = $"DID {did:X4} (brut)",
            Source = LiveSource.Oem,
            Did = did,
            Format = "hex",
            SourceText = $"DID 22 {did:X4}",
            Selected = true,
        });
        TxtRate.Text = $"DID {did:X4} adăugat. Pornește citirea.";
        Refresh();
    }
    private static bool TryHex(string text, out int value) =>
        int.TryParse(text.Trim().Replace("0x", "").Replace("0X", ""),
            System.Globalization.NumberStyles.HexNumber, null, out value);

    private async void ScanDids_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx.Session is not { } s || Running || CmbEcu.SelectedItem is not EcuInfo ecu) return;
        if (!TryHex(TxtFrom.Text, out var from) || !TryHex(TxtTo.Text, out var to) || to < from || to - from > 0x800)
        {
            TxtRate.Text = "Interval invalid (hex, maximum 2048 DID-uri).";
            return;
        }

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        Refresh();
        int found = 0;
        try
        {
            for (int did = from; did <= to; did++)
            {
                ct.ThrowIfCancellationRequested();
                if (_params.Any(p => p.Did == did && p.Source == LiveSource.Oem)) continue;
                var d = await s.RunAsync(u => { u.Select(ecu.Address); return u.ReadDidData(did, 250); }, ct);
                if (d == null) continue;
                found++;
                _params.Add(new LiveParam
                {
                    Name = $"DID {did:X4}",
                    Source = LiveSource.Oem,
                    Did = did,
                    Format = "hex",
                    SourceText = $"DID 22 {did:X4}",
                });
                TxtRate.Text = $"Caut… {did:X4} · {found} găsite";
            }
            TxtRate.Text = $"Gata: {found} DID-uri răspund pe 0x{ecu.Address:X2}. Bifează ce te interesează și pornește.";
        }
        catch (OperationCanceledException) { TxtRate.Text = $"Oprit — {found} DID-uri găsite."; }
        catch (Exception ex) { _ctx.Log("Căutare DID: " + ex.Message); TxtRate.Text = "Eroare."; }
        finally { _cts?.Dispose(); _cts = null; Refresh(); }
    }

    private void AddDid_Click(object sender, RoutedEventArgs e)
    {
        var txt = TxtDid.Text.Trim().Replace("0x", "").Replace("0X", "");
        if (!int.TryParse(txt, System.Globalization.NumberStyles.HexNumber, null, out var did) || did <= 0 || did > 0xFFFF)
        {
            TxtRate.Text = "DID invalid — scrie în hex, ex. F190.";
            return;
        }
        if (_params.Any(p => p.Did == did && p.Source == LiveSource.Oem))
        {
            TxtRate.Text = $"DID {did:X4} este deja în listă.";
            return;
        }
        _params.Add(new LiveParam
        {
            Name = $"DID {did:X4} (brut)",
            Source = LiveSource.Oem,
            Did = did,
            Format = "hex",
            SourceText = $"DID 22 {did:X4}",
            Selected = true,
        });
        TxtRate.Text = $"DID {did:X4} adăugat. Pornește citirea.";
        Refresh();
    }
    private int Interval() =>
        (CmbRate.SelectedItem as ComboBoxItem)?.Tag is string t && int.TryParse(t, out var ms) ? ms : 500;

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx.Session is not { } s || Running) return;
        var sel = _params.Where(p => p.Selected).ToList();
        if (sel.Count == 0)
        {
            MessageBox.Show("Bifează cel puțin un parametru.", "Valori reale");
            return;
        }
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        Refresh();
        var ecu = _loadedEcu;
        var interval = Interval();
        StreamWriter? csv = null;
        try
        {
            if (ChkRecord.IsChecked == true) csv = OpenCsv(sel);
            while (!ct.IsCancellationRequested && _ctx.Session == s)
            {
                var sw = Stopwatch.StartNew();
                var vals = await s.RunAsync(u =>
                {
                    u.Select(ecu);
                    return sel.Select(p => p.Read(u)).ToList();
                }, ct);
                for (int i = 0; i < sel.Count; i++) sel[i].Apply(vals[i].Value, vals[i].Text);
                if (csv != null)
                {
                    var sep = CultureInfo.CurrentCulture.TextInfo.ListSeparator;
                    csv.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff") + sep +
                                  string.Join(sep, sel.Select(p => p.Last?.ToString(CultureInfo.CurrentCulture) ?? "")));
                }
                DrawChart();
                TxtRate.Text = $"{sw.ElapsedMilliseconds} ms / ciclu · {sel.Count} parametri" + (csv != null ? " · înregistrez" : "");
                var wait = interval - (int)sw.ElapsedMilliseconds;
                if (wait > 0) await Task.Delay(wait, ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        catch (Exception ex) { _ctx.Log("Valori reale: " + ex.Message); }
        finally
        {
            csv?.Dispose();
            _cts?.Dispose();
            _cts = null;
            Refresh();
        }
    }

    private StreamWriter OpenCsv(List<LiveParam> sel)
    {
        Directory.CreateDirectory(DataFiles.Recordings);
        var file = Path.Combine(DataFiles.Recordings, $"valori_{ReportWriter.SafeName(_ctx.Vin)}_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
        var w = new StreamWriter(file, false, new System.Text.UTF8Encoding(true));
        var sep = CultureInfo.CurrentCulture.TextInfo.ListSeparator;
        w.WriteLine("Timp" + sep + string.Join(sep, sel.Select(p => ReportWriter.Csv($"{p.Name} [{p.Unit}]"))));
        _ctx.Log("Înregistrez în " + file);
        return w;
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        foreach (var p in _params) p.ResetStats();
        DrawChart();
    }

    private void GridLive_SelectionChanged(object sender, SelectionChangedEventArgs e) => DrawChart();
    private void Chart_SizeChanged(object sender, SizeChangedEventArgs e) => DrawChart();

    private void DrawChart()
    {
        ChartCanvas.Children.Clear();
        if (GridLive.SelectedItem is not LiveParam p)
        {
            TxtChartTitle.Text = "Selectează un rând din tabel";
            TxtBig.Text = "";
            TxtChartRange.Text = "";
            return;
        }
        TxtChartTitle.Text = p.Unit.Length > 0 ? $"{p.Name}  [{p.Unit}]" : p.Name;
        TxtBig.Text = p.ValueText;
        var h = p.History;
        double w = ChartCanvas.ActualWidth, ht = ChartCanvas.ActualHeight;
        if (h.Count < 2 || w < 10 || ht < 10)
        {
            TxtChartRange.Text = h.Count < 2 ? "Pornește citirea (parametrul trebuie bifat) pentru grafic." : "";
            return;
        }
        double min = h.Min(), max = h.Max();
        if (max - min < 1e-9) { max += 1; min -= 1; }

        var grid = (Brush)FindResource("Line");
        for (int g = 1; g < 4; g++)
        {
            var y = ht * g / 4;
            ChartCanvas.Children.Add(new System.Windows.Shapes.Line { X1 = 0, X2 = w, Y1 = y, Y2 = y, Stroke = grid, StrokeThickness = 1 });
        }

        var line = new System.Windows.Shapes.Polyline
        {
            Stroke = (Brush)FindResource("Cyan"),
            StrokeThickness = 2,
            StrokeLineJoin = PenLineJoin.Round,
        };
        var n = h.Count;
        for (int i = 0; i < n; i++)
            line.Points.Add(new Point(i * w / (n - 1), ht - (h[i] - min) / (max - min) * (ht - 8) - 4));
        ChartCanvas.Children.Add(line);
        TxtChartRange.Text = $"min {min:0.##}   ·   max {max:0.##}   ·   {n} eșantioane";
    }
}
