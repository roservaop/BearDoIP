using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BearDoIP.Core;
using BearDoIP.Transport;
using BearDoIP.Transport.J2534;
using BearDoIP.Transport.Cdc;
using BearDoIP.Views;

namespace BearDoIP;

public partial class MainWindow : Window
{
    private readonly DiagContext _ctx;
    private readonly Dictionary<string, UserControl> _views = new();
    private readonly Dictionary<string, string> _discoveredVin = new();
    private readonly DispatcherTimer _vbatTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private List<J2534Registry.Device> _devices = new();

    public MainWindow()
    {
        InitializeComponent();
        _ctx = new DiagContext(Log);
        _ctx.PropertyChanged += Ctx_PropertyChanged;
        _vbatTimer.Tick += Vbat_Tick;

        var ver = typeof(MainWindow).Assembly.GetName().Version;
        TxtVersion.Text = $"v{ver?.ToString(3)} · DoIP · J2534 · CDC TEST · UDS · nivel {(int)FeatureCatalog.ImplementedLevel} activ";

        try { DataFiles.EnsureDefaults(); } catch (Exception ex) { Log("Date: " + ex.Message); }
        // Libraries were constructed before the defaults existed on first run → reload once.
        _ctx.Procedures.Reload();
        _ctx.LiveDefs.Reload();
        _ctx.DtcDb.Reload();
        _ctx.EcuNames.Reload();

        CmbProfile.Items.Add("Automat · identificare după VIN");
        foreach (var p in VehicleProfile.All) CmbProfile.Items.Add(p);
        CmbProfile.SelectedIndex = 0;
        LoadJ2534Devices();
        LoadCdcPorts();
        BuildNav();
        Log($"Date editabile: {DataFiles.Root}");
        Log($"Proceduri: {_ctx.Procedures.All.Count} · definiții OEM coduri: {_ctx.DtcDb.OemCount}");
    }

    // ------------------------------------------------------------------ navigation
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Help_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(this,
            "Conectare\nPentru Bosch KTS prin USB, alege J2534 și driverul scris pe tester. Pentru o conexiune DoIP prin Ethernet, alege DoIP și apasă Caută. Profilul stabilește adresele folosite la diagnoză.\n\n" +
            "Vehicul și calculatoare\nDupă conectare, apasă Doar calculatoare pentru lista ECU sau Scanare completă pentru a citi și codurile de eroare.\n\n" +
            "Valori reale\nÎncepe cu pauza recomandată de 500 ms. O pauză mai mare este potrivită pentru valori care se schimbă lent, de exemplu temperatura.\n\n" +
            "Funcții speciale\nȚine cursorul peste o funcție din meniul lateral pentru descriere. Eticheta «curând» indică o funcție în dezvoltare.",
            "Ajutor Bear DoIP", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void BuildNav()
    {
        RadioButton? first = null;
        foreach (var grp in FeatureCatalog.All.GroupBy(f => f.Level))
        {
            NavPanel.Children.Add(new TextBlock
            {
                Text = FeatureCatalog.LevelTitle(grp.Key),
                Style = (Style)FindResource("NavHeader"),
            });
            foreach (var f in grp)
            {
                var row = new DockPanel { LastChildFill = true };
                if (!f.Implemented)
                {
                    var badge = new TextBlock
                    {
                        Text = f.Level == AccessLevel.Nivel3 ? "🔒" : "curând",
                        FontSize = 10.5,
                        Foreground = (Brush)FindResource("TextMid"),
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    DockPanel.SetDock(badge, Dock.Right);
                    row.Children.Add(badge);
                }
                var glyph = new TextBlock { Text = f.Glyph, Width = 28, FontSize = 15, VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(glyph, Dock.Left);
                row.Children.Add(glyph);
                row.Children.Add(new TextBlock
                {
                    Text = f.Title,
                    VerticalAlignment = VerticalAlignment.Center,
                    Opacity = f.Implemented ? 1.0 : 0.55,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });

                var rb = new RadioButton
                {
                    GroupName = "nav",
                    Style = (Style)FindResource("NavItem"),
                    Content = row,
                    ToolTip = f.Description,
                };
                var feature = f;
                rb.Checked += (_, _) => Navigate(feature);
                NavPanel.Children.Add(rb);
                first ??= rb;
            }
        }
        if (first != null) first.IsChecked = true;
    }

    private void Navigate(Feature f)
    {
        UserControl view;
        if (!f.Implemented)
        {
            view = new PlaceholderView(f);
        }
        else if (_views.TryGetValue(f.Id, out var cached))
        {
            view = cached;
        }
        else
        {
            view = f.Id switch
            {
                "vehicle" => new VehicleView(_ctx),
                "dtc" => new DtcView(_ctx),
                "live" => new LiveView(_ctx),
                "service" => new ServiceView(_ctx),
                "actuators" => new ServiceView(_ctx, "actuators"),
                "adapt" => new ServiceView(_ctx, "adapt"),
                "report" => new ReportView(_ctx),
                "expert" => new ExpertView(_ctx),
                _ => new PlaceholderView(f),
            };
            _views[f.Id] = view;
        }
        Host.Content = view;
        (view as IFeatureView)?.OnShown();
    }

    // ------------------------------------------------------------------ connection
    private void LoadJ2534Devices()
    {
        try
        {
            _devices = J2534Registry.List();
            CmbDevice.Items.Clear();
            foreach (var d in _devices) CmbDevice.Items.Add(d.Name);
            if (CmbDevice.Items.Count > 0) CmbDevice.SelectedIndex = 0;
            Log(_devices.Count == 0 ? "Niciun driver J2534 instalat." : $"Drivere J2534: {string.Join(", ", _devices.Select(d => d.Name))}");
        }
        catch (Exception ex) { Log("Registru J2534: " + ex.Message); }
    }

    private void Transport_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (PanelDoip == null || PanelJ2534 == null || PanelCdc == null) return;
        var mode = CmbTransport.SelectedIndex;
        PanelDoip.Visibility = mode == 0 ? Visibility.Visible : Visibility.Collapsed;
        PanelJ2534.Visibility = mode == 1 ? Visibility.Visible : Visibility.Collapsed;
        PanelCdc.Visibility = mode == 2 ? Visibility.Visible : Visibility.Collapsed;
        if (mode == 2) LoadCdcPorts();
    }

    private void RefreshCdc_Click(object sender, RoutedEventArgs e) => LoadCdcPorts();
    private void LoadCdcPorts()
    {
        if (CmbCdc == null) return;
        try
        {
            var previous = CmbCdc.SelectedItem as string;
            var ports = Stm32CdcTransport.ListPorts();
            CmbCdc.ItemsSource = ports;
            CmbCdc.SelectedItem = ports.Contains(previous ?? "") ? previous : null;
            if (ports.Length == 1) CmbCdc.SelectedIndex = 0;
        }
        catch (Exception ex) { Log("USB CDC: " + ex.Message); }
    }

    private async void Discover_Click(object sender, RoutedEventArgs e)
    {
        Log("DoIP: caut vehicule/gateway pe rețea (UDP 13400)…");
        var list = await Task.Run(() => DoipTransport.Discover(2000));
        if (list.Count == 0)
        {
            Log("Niciun răspuns DoIP. Verifică cablul Ethernet, adresa IP a PC-ului (169.254.x.x / DHCP) și contactul.");
            return;
        }
        _discoveredVin.Clear();
        foreach (var en in list)
        {
            Log($"  {en.Ip}   adresă logică 0x{en.LogicalAddr:X4}   VIN {en.Vin}");
            if (!string.IsNullOrWhiteSpace(en.Vin)) _discoveredVin[en.Ip] = en.Vin;
        }
        TxtIp.Text = list[0].Ip;
    }

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx.Session != null || !BtnConnect.IsEnabled) return;
        bool automatic = CmbProfile.SelectedIndex == 0;
        var prof = CmbProfile.SelectedItem as VehicleProfile ?? VehicleProfile.MercedesCan11;
        IUdsTransport t;
        TransportKind kind;
        string? knownVin = null;
        bool alreadyOpen = false;
        try
        {
            if (CmbTransport.SelectedIndex == 0)
            {
                var ip = TxtIp.Text.Trim();
                if (ip.Length == 0) ip = "169.254.100.1";
                t = new DoipTransport(ip);
                kind = TransportKind.DoIP;
                _discoveredVin.Remove(ip, out knownVin);
            }
            else if (CmbTransport.SelectedIndex == 2)
            {
                if (CmbCdc.SelectedItem is not string port)
                { Log("Selectează portul COM al interfeței BEAR STM32."); return; }
                if (automatic)
                { Log("USB CDC TEST: selectează explicit profilul CAN 11 sau 29 biți."); return; }
                t = new Stm32CdcTransport(port, prof.Is29);
                kind = TransportKind.Stm32Cdc;
            }
            else
            {
                if (CmbDevice.SelectedIndex < 0 || CmbDevice.SelectedIndex >= _devices.Count)
                {
                    Log("Niciun driver J2534 selectat.");
                    return;
                }
                var d = _devices[CmbDevice.SelectedIndex];
                if (automatic)
                {
                    BtnConnect.IsEnabled = CmbTransport.IsEnabled = CmbProfile.IsEnabled = PanelJ2534.IsEnabled = false;
                    SetStatus("Identificare VIN…", "Amber");
                    var detected = await Task.Run(() => DetectCanProfile(d));
                    if (detected == null)
                    {
                        SetConnectedUi(false);
                        Log("Profil neconfirmat: VIN indisponibil pe adresele testate. Verifică adaptorul și contactul sau alege un profil manual.");
                        return;
                    }
                    (t, prof, knownVin) = detected.Value;
                    alreadyOpen = true;
                }
                else t = new J2534Transport(d.DllPath, d.Name, prof.Is29);
                kind = TransportKind.J2534;
            }
        }
        catch (Exception ex) { SetConnectedUi(false); Log("Eroare inițializare adaptor: " + ex.Message); return; }

        BtnConnect.IsEnabled = CmbTransport.IsEnabled = CmbProfile.IsEnabled = PanelCdc.IsEnabled = false;
        SetStatus("Conectare…", "Amber");
        Log($"Conectare: {t.Name} · {prof.Name}");
        var ok = alreadyOpen || await Task.Run(() =>
        {
            try { return t.Open(); }
            catch (Exception ex) { Log("Open: " + ex.Message); return false; }
        });
        if (!ok)
        {
            if (t is J2534Transport j && j.LastError.Length > 0) Log(j.LastError);
            if (t is Stm32CdcTransport cdc) Log("CDC: " + cdc.LastError);
            if (t is J2534Transport) Log("KTS: verifică în DDC (Diagnostic Device Control) că modulul e adăugat și testat, iar ESI[tronic] e închis.");
            Log("Conectare eșuată. Verifică adaptorul, cablul și contactul (KL15).");
            t.Dispose();
            SetConnectedUi(false);
            return;
        }

        var session = new DiagSession(t, kind, prof.Is29);
        _ctx.Ecus.Clear();
        _ctx.Dtcs.Clear();
        _ctx.Profile = prof;
        _ctx.Vin = alreadyOpen ? knownVin! : "";
        _ctx.Session = session;
        SetConnectedUi(true);
        Log("Conectat.");
        if (t is Stm32CdcTransport usb) Log("CDC: " + usb.Name + " — numai citire; firmware experimental.");
        if (t is DoipTransport dt) Log($"DoIP: routing activation OK, gateway 0x{dt.EntityAddr:X4}.");

        if (_ctx.Vin.Length == 0)
        {
            try
            {
                var first = _ctx.DefaultEcu().Address;
                var vin = await session.RunAsync(u => { u.Select(first); return u.ReadVin(); });
                if (_ctx.Session != session) return;
                if (vin.Length == 17) _ctx.Vin = vin;
                else Log("VIN indisponibil la conectare — va fi căutat la scanarea calculatoarelor.");
            }
            catch (Exception ex) { Log("VIN: " + ex.Message); }
        }
        if (_ctx.Session != session) return;
        if (_ctx.Vin.Length == 0 && knownVin?.Length == 17) _ctx.Vin = knownVin;
        if (automatic && _ctx.Vin.Length == 17)
        {
            _ctx.Profile = ResolveProfile(_ctx.Vin, prof.Is29, kind);
            Log("Profil automat: " + _ctx.Profile.Name);
        }
        _vbatTimer.Start();
        Vbat_Tick(null, EventArgs.Empty);
    }

    private static VehicleProfile ResolveProfile(string vin, bool extended, TransportKind kind)
    {
        if (VehicleProfile.ByVin(vin) == null)
            return extended ? VehicleProfile.GenericCan29 : VehicleProfile.GenericCan11;
        if (extended) return VehicleProfile.MercedesCan29;
        if (kind == TransportKind.DoIP) return VehicleProfile.MercedesCan11;
        return VehicleCatalog.Series(vin) switch
        {
            "203" or "209" => VehicleProfile.Mercedes203209,
            "211" or "219" => VehicleProfile.Mercedes211219,
            _ => VehicleProfile.MercedesCan11
        };
    }

    private (IUdsTransport Transport, VehicleProfile Profile, string Vin)? DetectCanProfile(J2534Registry.Device device)
    {
        foreach (var candidate in new[] { VehicleProfile.GenericCan11, VehicleProfile.GenericCan29 })
        {
            var transport = new J2534Transport(device.DllPath, device.Name, candidate.Is29);
            bool retain = false;
            try
            {
                if (!transport.Open()) { Log(transport.LastError); continue; }
                var client = new BearDoIP.Uds.UdsClient(transport) { Is29Default = candidate.Is29 };
                client.Select(candidate.ObdEcu);
                string vin = client.ReadVin();
                if (vin.Length != 17 || vin.Any(c => !char.IsAsciiLetterOrDigit(c) || c is 'I' or 'O' or 'Q')) continue;
                var profile = ResolveProfile(vin, candidate.Is29, TransportKind.J2534);
                retain = true;
                return (transport, profile, vin);
            }
            catch (Exception ex) { Log(candidate.Name + ": " + ex.Message); }
            finally { if (!retain) transport.Dispose(); }
        }
        return null;
    }

    private async void Disconnect_Click(object sender, RoutedEventArgs e)
    {
        var s = _ctx.Session;
        if (s == null) return;
        _vbatTimer.Stop();
        _ctx.Session = null; // screens stop their loops on this
        BtnDisconnect.IsEnabled = false;
        await s.CloseAsync();
        SetConnectedUi(false);
        TxtVbat.Text = "—";
        Log("Deconectat.");
    }

    private async void Vbat_Tick(object? sender, EventArgs e)
    {
        var s = _ctx.Session;
        if (s == null) return;
        try
        {
            var (ran, v) = await s.TryRunAsync(_ => s.Transport.ReadBatteryVoltage());
            if (!ran) return;
            if (v is double volts)
            {
                TxtVbat.Text = $"{volts:0.0} V";
                TxtVbat.Foreground = (Brush)FindResource(volts < 12.0 ? "Amber" : "Lime");
            }
            else TxtVbat.Text = "—";
        }
        catch { /* session closed meanwhile */ }
    }

    private void Ctx_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DiagContext.Vin))
        {
            TxtVin.Text = _ctx.Vin.Length == 0 ? "—" : _ctx.Vin;
            if (_ctx.Vin.Length == 17)
            {
                Log("VIN: " + _ctx.Vin);
                if (VehicleCatalog.Series(_ctx.Vin) is string series)
                    Log($"Identificare automată Mercedes · seria {series}.");
            }
        }
    }

    private void SetConnectedUi(bool c)
    {
        SetStatus(c ? "Conectat" : "Deconectat", c ? "Lime" : "Danger");
        BtnConnect.IsEnabled = !c;
        BtnDisconnect.IsEnabled = c;
        CmbTransport.IsEnabled = !c;
        CmbProfile.IsEnabled = !c;
        PanelDoip.IsEnabled = !c;
        PanelJ2534.IsEnabled = !c;
        PanelCdc.IsEnabled = !c;
        if (!c) TxtVin.Text = _ctx.Vin.Length == 0 ? "—" : _ctx.Vin;
        (Host.Content as IFeatureView)?.OnShown();
    }

    private void SetStatus(string text, string brushKey)
    {
        StatusText.Text = text;
        StatusDot.Fill = (Brush)FindResource(brushKey);
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        _vbatTimer.Stop();
        try { _ctx.Session?.Dispose(); } catch { }
    }

    // ------------------------------------------------------------------ log
    public void Log(string msg)
    {
        Dispatcher.InvokeAsync(() =>
        {
            if (TxtLog.Text.Length > 200_000) TxtLog.Text = TxtLog.Text[^100_000..];
            TxtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {msg}\n");
            TxtLog.ScrollToEnd();
        });
    }
}
