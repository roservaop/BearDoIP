using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BearDoIP.Core;
using BearDoIP.Transport;
using BearDoIP.Transport.J2534;
using BearDoIP.Views;

namespace BearDoIP;

public partial class MainWindow : Window
{
    private readonly DiagContext _ctx;
    private readonly Dictionary<string, UserControl> _views = new();
    private readonly Dictionary<string, string> _discoveredVin = new();
    private readonly DispatcherTimer _vbatTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private List<J2534Registry.Device> _devices = new();
    private StreamWriter? _logFile;

    public MainWindow()
    {
        InitializeComponent();
        _ctx = new DiagContext(Log);
        _ctx.PropertyChanged += Ctx_PropertyChanged;
        _ctx.TraceLine += l => { try { _logFile?.WriteLine("  · " + l); } catch { } };
        _vbatTimer.Tick += Vbat_Tick;

        var ver = typeof(MainWindow).Assembly.GetName().Version;
        TxtVersion.Text = $"v{ver?.ToString(3)} · DoIP · J2534 · UDS · nivel {(int)FeatureCatalog.ImplementedLevel} activ";

        try { DataFiles.EnsureDefaults(); } catch (Exception ex) { Log("Date: " + ex.Message); }
        // Libraries were constructed before the defaults existed on first run → reload once.
        _ctx.Procedures.Reload();
        _ctx.LiveDefs.Reload();
        _ctx.DtcDb.Reload();
        _ctx.EcuNames.Reload();

        foreach (var p in VehicleProfile.All) CmbProfile.Items.Add(p);
        CmbProfile.SelectedIndex = 0;
        LoadJ2534Devices();
        BuildNav();
        Log($"Date editabile: {DataFiles.Root}");
        Log($"Proceduri: {_ctx.Procedures.All.Count} · definiții OEM coduri: {_ctx.DtcDb.OemCount}");
    }

    // ------------------------------------------------------------------ navigation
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
                "report" => new ReportView(_ctx),
                "expert" => new ExpertView(_ctx),
                "dids" => new DidView(_ctx),
                "session" => new SessionView(_ctx),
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
        if (PanelDoip == null || PanelJ2534 == null) return; // fires during InitializeComponent
        var doip = CmbTransport.SelectedIndex == 0;
        PanelDoip.Visibility = doip ? Visibility.Visible : Visibility.Collapsed;
        PanelJ2534.Visibility = doip ? Visibility.Collapsed : Visibility.Visible;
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

    /// <summary>Profil potrivit unui VIN: întâi după serie, apoi după WMI.</summary>
    private static VehicleProfile? ProfileForVin(string vin)
    {
        if (vin.Length < 17) return null;
        if (VehicleCatalog.Series(vin) is string series &&
            VehicleProfile.All.FirstOrDefault(p => p.Series == series) is { } bySeries)
            return bySeries;
        return VehicleProfile.ByVin(vin);
    }

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx.Session != null) return;
        var prof = CmbProfile.SelectedItem as VehicleProfile ?? VehicleProfile.MercedesCan11;
        if (_discoveredVin.TryGetValue(TxtIp.Text.Trim(), out var announced) && ProfileForVin(announced) is { } fromVin)
        {
            prof = fromVin;
            CmbProfile.SelectedItem = fromVin;
            Log($"Profil ales automat din VIN-ul anunțat: {fromVin.Name}");
        }
        IUdsTransport t;
        TransportKind kind;
        string? knownVin = null;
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
            else
            {
                if (CmbDevice.SelectedIndex < 0 || CmbDevice.SelectedIndex >= _devices.Count)
                {
                    Log("Niciun driver J2534 selectat.");
                    return;
                }
                var d = _devices[CmbDevice.SelectedIndex];
                t = new J2534Transport(d.DllPath, d.Name, prof.Is29);
                kind = TransportKind.J2534;
            }
        }
        catch (Exception ex) { Log("Eroare inițializare adaptor: " + ex.Message); return; }

        BtnConnect.IsEnabled = false;
        SetStatus("Conectare…", "Amber");
        Log($"Conectare: {t.Name} · {prof.Name}");
        var ok = await Task.Run(() =>
        {
            try { return t.Open(); }
            catch (Exception ex) { Log("Open: " + ex.Message); return false; }
        });
        if (!ok)
        {
            if (t is J2534Transport j && j.LastError.Length > 0) Log(j.LastError);
            if (t is J2534Transport) Log("KTS: verifică în DDC (Diagnostic Device Control) că modulul e adăugat și testat, iar ESI[tronic] e închis.");
            Log("Conectare eșuată. Verifică adaptorul, cablul și contactul (KL15).");
            t.Dispose();
            BtnConnect.IsEnabled = true;
            SetStatus("Deconectat", "Danger");
            return;
        }

        var session = new DiagSession(t, kind, prof.Is29);
        _ctx.Ecus.Clear();
        _ctx.Dtcs.Clear();
        _ctx.Profile = prof;
        _ctx.Vin = "";
        _ctx.Session = session;
        SetConnectedUi(true);
        StartLogFile();
        Log("Conectat.");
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
        if (_ctx.Vin.Length == 17 && ProfileForVin(_ctx.Vin) is { } corrected && corrected.Id != _ctx.Profile?.Id)
        {
            _ctx.Profile = corrected;
            CmbProfile.SelectedItem = corrected;
            Log($"Profil corectat după VIN: {corrected.Name}");
        }
        _vbatTimer.Start();
        Vbat_Tick(null, EventArgs.Empty);
    }

    private async void Disconnect_Click(object sender, RoutedEventArgs e)
    {
        var s = _ctx.Session;
        if (s == null) return;
        _vbatTimer.Stop();
        _ctx.Session = null; // screens stop their loops on this
        BtnDisconnect.IsEnabled = false;
        await s.CloseAsync();
        StopLogFile();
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
        StopLogFile();
        _vbatTimer.Stop();
        try { _ctx.Session?.Dispose(); } catch { }
    }

    // ------------------------------------------------------------------ log
    private void StartLogFile()
    {
        try
        {
            Directory.CreateDirectory(DataFiles.Recordings);
            var path = Path.Combine(DataFiles.Recordings, $"log_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
            _logFile = new StreamWriter(path, true) { AutoFlush = true };
            _logFile.WriteLine($"# sesiune {DateTime.Now:yyyy-MM-dd HH:mm:ss} · {_ctx.Profile?.Name} · VIN {_ctx.Vin}");
        }
        catch (Exception ex) { _logFile = null; Log("Jurnal: " + ex.Message); }
    }

    private void StopLogFile()
    {
        try { _logFile?.WriteLine($"# sfârșit {DateTime.Now:yyyy-MM-dd HH:mm:ss}"); _logFile?.Dispose(); } catch { }
        _logFile = null;
    }

    public void Log(string msg)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {msg}";
        try { _logFile?.WriteLine(line); } catch { }
        Dispatcher.InvokeAsync(() =>
        {
            if (TxtLog.Text.Length > 200_000) TxtLog.Text = TxtLog.Text[^100_000..];
            TxtLog.AppendText(line + "\n");
            TxtLog.ScrollToEnd();
        });
    }
}
