using System.Windows;
using System.Windows.Controls;
using BearDoIP.Core;
using BearDoIP.Modules;

namespace BearDoIP.Views;

public partial class VehicleView : UserControl, IFeatureView
{
    private readonly DiagContext _ctx;
    private CancellationTokenSource? _cts;

    public VehicleView(DiagContext ctx)
    {
        InitializeComponent();
        _ctx = ctx;
        GridEcu.ItemsSource = _ctx.Ecus;
        _ctx.PropertyChanged += (_, _) => Refresh();
        _ctx.Ecus.CollectionChanged += (_, _) => Refresh();
    }

    public void OnShown() => Refresh();

    private bool Busy => _cts != null;

    private void Refresh()
    {
        TxtVin.Text = _ctx.Vin.Length == 0 ? "VIN necunoscut" : _ctx.Vin;
        var s = _ctx.Session;
        TxtInfo.Text = s == null
            ? "Neconectat — alege adaptorul și profilul în bara de sus, apoi Conectează."
            : $"{s.Transport.Name}   ·   {_ctx.Profile.Name}   ·   {_ctx.Ecus.Count} calculatoare   ·   {_ctx.Dtcs.Count} coduri";
        BtnFull.IsEnabled = BtnScan.IsEnabled = s != null && !Busy;
        BtnStop.IsEnabled = Busy;
        BtnIdent.IsEnabled = s != null && !Busy && GridEcu.SelectedItem is EcuInfo;
        BtnRename.IsEnabled = GridEcu.SelectedItem is EcuInfo;
    }

    private void Full_Click(object sender, RoutedEventArgs e) => _ = RunScan(true);
    private void Scan_Click(object sender, RoutedEventArgs e) => _ = RunScan(false);
    private void Stop_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private async Task RunScan(bool withDtc)
    {
        var s = _ctx.Session;
        if (s == null || Busy) return;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _ctx.Ecus.Clear();
        _ctx.Dtcs.Clear();
        ListIdent.ItemsSource = null;
        Refresh();
        var progress = new Progress<ScanProgress>(p => { Prog.Value = p.Percent; TxtProgress.Text = p.Message; });
        _ctx.Log(withDtc ? "Scanare completă pornită…" : "Scanare calculatoare pornită…");
        try
        {
            var prof = _ctx.Profile;
            var found = await s.RunAsync(u => EcuScanner.Scan(u, s, prof, _ctx.EcuNames, progress, ct), ct);
            foreach (var ecu in found) _ctx.Ecus.Add(ecu);
            _ctx.Log($"Scanare: {found.Count} calculatoare găsite.");

            if (_ctx.Vin.Length != 17 && found.Count > 0)
            {
                var vin = await s.RunAsync(u => EcuScanner.FindVin(u, found), ct);
                if (vin.Length == 17) _ctx.Vin = vin;
            }
            if (withDtc) await DtcService.ReadAllAsync(_ctx, false, progress, ct);
        }
        catch (OperationCanceledException) { _ctx.Log("Scanare oprită de utilizator."); TxtProgress.Text = "Oprit."; }
        catch (Exception ex) { _ctx.Log("Eroare scanare: " + ex.Message); TxtProgress.Text = "Eroare."; }
        finally
        {
            _cts.Dispose();
            _cts = null;
            Prog.Value = 0;
            Refresh();
        }
    }

    private void GridEcu_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GridEcu.SelectedItem is EcuInfo ecu)
        {
            TxtEcuTitle.Text = ecu.Display;
            TxtRename.Text = ecu.Name;
            ListIdent.ItemsSource = ecu.Ident.Count > 0 ? ecu.Ident : null;
        }
        Refresh();
    }

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (GridEcu.SelectedItem is not EcuInfo ecu || string.IsNullOrWhiteSpace(TxtRename.Text)) return;
        try
        {
            _ctx.EcuNames.Save(_ctx.Profile.Brand, ecu.Address, TxtRename.Text);
            ecu.Name = TxtRename.Text.Trim();
            TxtEcuTitle.Text = ecu.Display;
            _ctx.Log($"Nume salvat: {EcuNameLibrary.AddrKey(ecu.Address)} = {ecu.Name}  ({EcuNameLibrary.UserFile(_ctx.Profile.Brand)})");
        }
        catch (Exception ex) { _ctx.Log("Salvare nume: " + ex.Message); }
    }

    private async void Ident_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx.Session is not { } s || GridEcu.SelectedItem is not EcuInfo ecu) return;
        BtnIdent.IsEnabled = false;
        try
        {
            var ident = await s.RunAsync(u => EcuScanner.ReadIdent(u, ecu.Address));
            ecu.Ident = ident;
            ListIdent.ItemsSource = ident;
            var name = ident.FirstOrDefault(k => k.Key.Contains("F197")).Value;
            if (!string.IsNullOrWhiteSpace(name) && _ctx.EcuNames.Lookup(_ctx.Profile.Brand, ecu.Address) == null)
                ecu.Name = name;
            TxtEcuTitle.Text = ecu.Display;
        }
        catch (Exception ex) { _ctx.Log("Identificare: " + ex.Message); }
        finally { Refresh(); }
    }
}
