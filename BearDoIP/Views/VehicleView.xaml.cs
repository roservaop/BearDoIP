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
        TxtVin.Text = W177Identity.IsKnownVin(_ctx.Vin) ? $"Mercedes-Benz W177.184 (familie VIN A180) · {_ctx.Vin}" : VehicleCatalog.Series(_ctx.Vin) is string series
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
                        var label = VehicleCatalog.DiagnosticName(ecu.SystemName);
                        if (label == null && u.TrySelect(ecu.Address, _ctx.Log))
                            label = VehicleCatalog.DiagnosticName(EcuScanner.ReadText(u, 0xF19E))
                                ?? VehicleCatalog.DiagnosticName(EcuScanner.ReadText(u, 0xF100));
                        if (W907Identity.IsKnownVin(_ctx.Vin) && s.Kind == TransportKind.J2534 && !s.Is29)
                        {
                            var mapped = _ctx.EcuNames.Lookup(prof.Brand, ecu.Address, _ctx.Vin);
                            if (mapped != null) label = mapped;
                            if (ecu.Address is 0x07E007E8 or 0x07E407EC or 0x064105C1)
                            {
                                if (u.TrySelect(ecu.Address, _ctx.Log))
                                    label = W907Identity.ConfirmedName(ecu.Address, u.ReadDidData(0xF100, 800))
                                        ?? mapped ?? label;
                            }
                        }
                        if (W177Identity.IsKnownVin(_ctx.Vin) && s.Kind == TransportKind.J2534 && !s.Is29 &&
                            u.TrySelect(ecu.Address, _ctx.Log))
                            label = W177Identity.ConfirmedName(_ctx.Vin, ecu.Address, u.ReadDidData(0xF100, 800)) ?? label;
                        if (label != null) ecu.Name = label;
                        else if (series is ("203" or "209" or "211" or "219") && s.Kind == TransportKind.J2534 && !s.Is29 && string.IsNullOrEmpty(ecu.SystemName)
                            && (ecu.Name.StartsWith("Calculator ") || ecu.Name.EndsWith("(candidat din export CAN)")))
                        {
                            var profile = series is "203" or "209" ? VehicleProfile.Mercedes203209 : VehicleProfile.Mercedes211219;
                            ecu.Name = MercedesCanReference.Lookup(profile.Id, ecu.Address) is string candidate
                                ? $"{candidate} (candidat din export CAN)" : "Calculator " + ecu.AddressText;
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
            var system = ident.FirstOrDefault(k => k.Key.Contains("F197")).Value;
            var dataset = ident.FirstOrDefault(k => k.Key.Contains("F19E")).Value;
            var mercedes = _ctx.Profile.Brand == "Mercedes-Benz" || VehicleCatalog.Series(_ctx.Vin) != null;
            if (mercedes && (VehicleCatalog.Definition(dataset) ?? VehicleCatalog.Definition(system)) is { } definition)
                ident.Add(new("Fișier de referință din catalog", $"{definition.Variant}.smr-d · ODX {definition.Odx} · revizia {definition.Revision}"));
            ecu.Ident = ident;
            ListIdent.ItemsSource = ident;
            var name = system != null && !System.Text.RegularExpressions.Regex.IsMatch(system, @"^[0-9A-F]{2}( [0-9A-F]{2})*$") ? system : null;
            if (mercedes)
                name = VehicleCatalog.DiagnosticName(dataset) ?? VehicleCatalog.DiagnosticName(system) ?? VehicleCatalog.DiagnosticName(ident.FirstOrDefault(k => k.Key.Contains("F100")).Value) ?? name;
            if (!string.IsNullOrWhiteSpace(name) && !ecu.HasExplicitName && _ctx.EcuNames.Lookup(_ctx.Profile.Brand, ecu.Address) == null)
                ecu.Name = name;
            TxtEcuTitle.Text = ecu.Display;
        }
        catch (Exception ex) { _ctx.Log("Identificare: " + ex.Message); }
        finally { Refresh(); }
    }
}
