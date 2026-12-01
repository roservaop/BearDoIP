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
        TxtVin.Text = VehicleCatalog.Series(_ctx.Vin) is string series
            ? $"Mercedes-Benz {series} · {_ctx.Vin}" : _ctx.Vin.Length == 0 ? "VIN necunoscut" : _ctx.Vin;
        var s = _ctx.Session;
        TxtInfo.Text = s == null
            ? "Neconectat — alege adaptorul și profilul în bara de sus, apoi Conectează."
            : $"{s.Transport.Name}   ·   {_ctx.Profile.Name}   ·   {_ctx.Ecus.Count} calculatoare   ·   {_ctx.Dtcs.Count} coduri";
        BtnFull.IsEnabled = BtnScan.IsEnabled = s != null && !Busy;
        BtnStop.IsEnabled = Busy;
        BtnIdent.IsEnabled = s != null && !Busy && GridEcu.SelectedItem is EcuInfo;
        BtnRename.IsEnabled = GridEcu.SelectedItem is EcuInfo;
    }

    private void Catalog_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string fileName }) return;
        var path = Path.Combine(AppContext.BaseDirectory, "Catalog", fileName);
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show($"Deschide manual catalogul din {path}.\n{ex.Message}"); }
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
            var found = await s.RunAsync(u => EcuScanner.Scan(u, s, prof, _ctx.EcuNames, progress, ct, _ctx.Log), ct);
            if (_ctx.Session != s) return;
            _ctx.Log($"Scanare: {found.Count} calculatoare găsite.");

            if (_ctx.Vin.Length != 17 && found.Count > 0)
            {
                var vin = await s.RunAsync(u => EcuScanner.FindVin(u, found, _ctx.Log), ct);
                if (_ctx.Session != s) return;
                if (vin.Length == 17) _ctx.Vin = vin;
            }
            var series = VehicleCatalog.Series(_ctx.Vin);
            if (series != null || prof.Brand == "Mercedes-Benz")
                await s.RunAsync(u =>
                {
                    foreach (var ecu in found)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (ecu.State != "răspunde" || ecu.HasExplicitName) continue;
                        if (series is "177" or null)
                        {
                            var label = VehicleCatalog.Name177(ecu.SystemName);
                            if (label == null && u.TrySelect(ecu.Address, _ctx.Log))
                                label = VehicleCatalog.Name177(EcuScanner.ReadText(u, 0xF19E));
                            if (label != null) ecu.Name = label;
                        }
                        else if (s.Kind == TransportKind.J2534 && !s.Is29 && string.IsNullOrEmpty(ecu.SystemName)
                            && (ecu.Name.StartsWith("Calculator ") || ecu.Name.EndsWith("(candidat din export CAN)")))
                        {
                            var profile = series is "203" or "209" ? VehicleProfile.Mercedes203209 : VehicleProfile.Mercedes211219;
                            ecu.Name = MercedesCanReference.Lookup(profile.Id, ecu.Address) is string label
                                ? $"{label} (candidat din export CAN)" : "Calculator " + ecu.AddressText;
                        }
                    }
                    return true;
                }, ct);
            if (_ctx.Session != s) return;
            foreach (var ecu in found) _ctx.Ecus.Add(ecu);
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
            if (_ctx.Profile.Brand == "Mercedes-Benz" && VehicleCatalog.Series(_ctx.Vin) is ("177" or null))
                name = VehicleCatalog.Name177(name) ?? VehicleCatalog.Name177(ident.FirstOrDefault(k => k.Key.Contains("F19E")).Value) ?? name;
            if (string.IsNullOrWhiteSpace(name))
                name = EcuNameLibrary.FromMercedesPartNumber(ident.FirstOrDefault(k => k.Key.Contains("F111")).Value ?? "");
            if (!string.IsNullOrWhiteSpace(name) && !ecu.HasExplicitName && _ctx.EcuNames.Lookup(_ctx.Profile.Brand, ecu.Address) == null)
                ecu.Name = name;
            TxtEcuTitle.Text = ecu.Display;
        }
        catch (Exception ex) { _ctx.Log("Identificare: " + ex.Message); }
        finally { Refresh(); }
    }
}
