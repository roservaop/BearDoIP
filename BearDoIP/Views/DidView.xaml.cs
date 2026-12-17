using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using BearDoIP.Core;
using BearDoIP.Modules;

namespace BearDoIP.Views;

public partial class DidView : UserControl, IFeatureView
{
    private sealed class Row
    {
        public string Did { get; init; } = "";
        public string State { get; init; } = "";
        public int Length { get; init; }
        public string Data { get; init; } = "";
        public string LastSeen { get; init; } = "";
    }

    private readonly DiagContext _ctx;
    private readonly ObservableCollection<Row> _rows = new();
    private CancellationTokenSource? _cts;

    public DidView(DiagContext ctx)
    {
        InitializeComponent();
        _ctx = ctx;
        GridDid.ItemsSource = _rows;
        CmbEcu.SelectionChanged += (_, _) => ShowLearned();
    }

    public void OnShown()
    {
        var sel = CmbEcu.SelectedItem;
        CmbEcu.Items.Clear();
        foreach (var e in _ctx.Ecus) CmbEcu.Items.Add(e);
        if (sel != null && CmbEcu.Items.Contains(sel)) CmbEcu.SelectedItem = sel;
        else if (CmbEcu.Items.Count > 0) CmbEcu.SelectedIndex = 0;
        Refresh();
    }

    private bool Busy => _cts != null;

    private void Refresh()
    {
        var ready = _ctx.Session != null && !Busy;
        BtnStart.IsEnabled = ready && CmbEcu.Items.Count > 0;
        BtnStop.IsEnabled = Busy;
        BtnExport.IsEnabled = _rows.Count > 0;
        CmbEcu.IsEnabled = !Busy;
    }

    private static bool TryHex(string text, out int value) =>
        int.TryParse(text.Trim().Replace("0x", "").Replace("0X", ""),
            NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);

    private void ShowLearned()
    {
        _rows.Clear();
        if (CmbEcu.SelectedItem is not EcuInfo ecu) { Refresh(); return; }
        var series = _ctx.Profile?.Series ?? "";
        foreach (var e in DidDatabase.Load(series).Values
                     .Where(x => x.Address == ecu.Address).OrderBy(x => x.Did))
            _rows.Add(new Row
            {
                Did = $"0x{e.Did:X4}",
                State = e.Nrc >= 0 ? $"NRC 0x{e.Nrc:X2}" : "OK",
                Length = e.Hex.Length / 2,
                Data = e.Hex,
                LastSeen = e.LastSeen,
            });
        TxtProgress.Text = _rows.Count == 0 ? "Niciun DID cunoscut pentru acest calculator." : $"{_rows.Count} DID-uri din baza locală.";
        Refresh();
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx.Session is not { } s || Busy) return;
        if (CmbEcu.SelectedItem is not EcuInfo ecu) { TxtProgress.Text = "Alege un calculator."; return; }
        if (!TryHex(TxtFrom.Text, out var from) || !TryHex(TxtTo.Text, out var to) || to < from)
        { TxtProgress.Text = "Interval invalid — scrie în hex, ex. F180 / F1FF."; return; }

        var count = to - from + 1;
        if (count > 0x1000 && MessageBox.Show(
                $"{count} DID-uri, cu timeout 150 ms înseamnă câteva minute.\n\nContinui?",
                "Interval mare", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        var timeout = int.TryParse(TxtTimeout.Text, out var t) ? Math.Clamp(t, 50, 2000) : 150;
        _rows.Clear();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        Refresh();
        var progress = new Progress<ScanProgress>(p => TxtProgress.Text = p.Message);
        try
        {
            var hits = await s.RunAsync(u => DidScanner.Scan(u, ecu.Address, from, to, timeout, progress, ct, _ctx.Log), ct);
            DidDatabase.Remember(_ctx.Profile?.Series ?? "", ecu.Address, hits);
            foreach (var h in hits.Where(h => ChkOnlyOk.IsChecked != true || h.Ok).OrderBy(h => h.Did))
                _rows.Add(new Row
                {
                    Did = $"0x{h.Did:X4}",
                    State = h.Ok ? "OK" : $"NRC 0x{h.Nrc:X2}",
                    Length = h.Data.Length,
                    Data = Convert.ToHexString(h.Data),
                    LastSeen = DateTime.Now.ToString("HH:mm:ss"),
                });
            TxtProgress.Text = $"{hits.Count(h => h.Ok)} răspunsuri OK din {count} DID-uri.";
        }
        catch (OperationCanceledException) { TxtProgress.Text = "Oprit."; }
        catch (Exception ex) { _ctx.Log("Scanare DID: " + ex.Message); }
        finally { _cts.Dispose(); _cts = null; Refresh(); }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            FileName = "dids.csv",
            Filter = "CSV|*.csv",
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            using var w = new StreamWriter(dlg.FileName);
            w.WriteLine("DID,Stare,Lungime,Date,Vazut");
            foreach (var r in _rows) w.WriteLine($"{r.Did},{r.State},{r.Length},{r.Data},{r.LastSeen}");
            TxtProgress.Text = "Export: " + dlg.FileName;
        }
        catch (Exception ex) { TxtProgress.Text = "Export eșuat: " + ex.Message; }
    }
}
