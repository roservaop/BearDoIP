using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using BearDoIP.Transport;
using BearDoIP.Transport.J2534;
using BearDoIP.Uds;

namespace BearDoIP;

public partial class MainWindow : Window
{
    private IUdsTransport? _transport;
    private UdsClient? _uds;
    private bool _is29 = true;
    private List<J2534Registry.Device> _devices = new();
    private readonly ObservableCollection<DtcRow> _rows = new();

    public sealed class DtcRow
    {
        public string Ecu { get; init; } = "";
        public string Code { get; init; } = "";
        public string Status { get; init; } = "";
    }

    public MainWindow()
    {
        InitializeComponent();
        GridDtc.ItemsSource = _rows;
        LoadJ2534Devices();
    }

    private void LoadJ2534Devices()
    {
        try
        {
            _devices = J2534Registry.List();
            CmbDevice.Items.Clear();
            foreach (var d in _devices) CmbDevice.Items.Add($"{d.Name}  —  {d.DllPath}");
            if (CmbDevice.Items.Count > 0) CmbDevice.SelectedIndex = 0;
        }
        catch (Exception ex) { Log("Registru J2534: " + ex.Message); }
    }

    private void Transport_Changed(object sender, RoutedEventArgs e)
    {
        if (PanelDoip == null || PanelJ2534 == null) return; // fires during InitializeComponent
        var doip = RbDoip.IsChecked == true;
        PanelDoip.Visibility = doip ? Visibility.Visible : Visibility.Collapsed;
        PanelJ2534.Visibility = doip ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (_transport != null) return;
        IUdsTransport t;
        try
        {
            if (RbDoip.IsChecked == true)
            {
                var ip = TxtIp.Text.Trim();
                if (string.IsNullOrEmpty(ip)) ip = "169.254.100.1";
                t = new DoipTransport(ip);
                _is29 = true;
                Log($"DoIP: conectare la {ip} …");
            }
            else
            {
                if (_devices.Count == 0 || CmbDevice.SelectedIndex < 0) { Log("Niciun driver J2534 selectat."); return; }
                _is29 = Chk29.IsChecked == true;
                t = new J2534Transport(_devices[CmbDevice.SelectedIndex].DllPath);
                Log($"J2534: {_devices[CmbDevice.SelectedIndex].Name} …");
            }
        }
        catch (Exception ex) { Log("Eroare inițializare: " + ex.Message); return; }

        BtnConnect.IsEnabled = false;
        var ok = await Task.Run(() => { try { return t.Open(); } catch { return false; } });
        if (!ok)
        {
            Log("Conectare eșuată. Verifică IP-ul/driverul și legătura la mașină.");
            t.Dispose();
            BtnConnect.IsEnabled = true;
            return;
        }
        _transport = t;
        _uds = new UdsClient(t);
        SetConnected(true);
        Log("Conectat.");

        var uds = _uds;
        var is29 = _is29;
        var vinTarget = is29 ? 0x10 : 0x7E8;
        var vin = await Task.Run(() => { uds.Select(vinTarget, is29); return uds.ReadVin(); });
        TxtVin.Text = string.IsNullOrEmpty(vin) ? "(indisponibil)" : vin;
        if (!string.IsNullOrEmpty(vin)) Log("VIN: " + vin);
    }

    private void Disconnect_Click(object sender, RoutedEventArgs e)
    {
        try { _transport?.Dispose(); } catch { }
        _transport = null; _uds = null;
        _rows.Clear(); TxtVin.Text = "—"; TxtSummary.Text = "";
        SetConnected(false);
        Log("Deconectat.");
    }

    private async void Scan_Click(object sender, RoutedEventArgs e)
    {
        if (_uds == null) return;
        var uds = _uds;
        var is29 = _is29;
        SetActionsEnabled(false);
        _rows.Clear();
        Log("Scanez ECU-urile și citesc codurile…");

        var result = await Task.Run(() =>
        {
            var list = new List<DtcRow>();
            int ecu = 0, dtc = 0;
            foreach (var a in Candidates(is29))
            {
                uds.Select(a, is29);
                if (!uds.DiagnosticSession(0x03).Positive) continue;
                ecu++;
                var r = uds.ReadDtc(0xFF);
                if (r.Positive && r.Sid == 0x59)
                {
                    foreach (var d in DtcCodec.ParseUds1902(r.Raw))
                    {
                        list.Add(new DtcRow { Ecu = $"0x{a:X2}", Code = d.Code, Status = $"0x{d.Status:X2}" });
                        dtc++;
                    }
                }
                uds.DiagnosticSession(0x01);
            }
            return (list, ecu, dtc);
        });

        foreach (var row in result.list) _rows.Add(row);
        TxtSummary.Text = $"{result.ecu} ECU-uri · {result.dtc} coduri";
        Log($"Gata: {result.ecu} ECU-uri, {result.dtc} coduri.");
        SetActionsEnabled(true);
    }

    private async void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (_uds == null) return;
        var choice = MessageBox.Show(
            "Se trimite ștergerea (UDS 14) pe toate ECU-urile găsite. Continui?",
            "Confirmare ștergere", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (choice != MessageBoxResult.Yes) return;

        var uds = _uds;
        var is29 = _is29;
        SetActionsEnabled(false);
        var cleared = await Task.Run(() =>
        {
            int n = 0;
            foreach (var a in Candidates(is29))
            {
                uds.Select(a, is29);
                if (!uds.DiagnosticSession(0x03).Positive) continue;
                var r = uds.ClearDtc(0xFFFFFF);
                if (r.Positive && r.Sid == 0x54) n++;
                uds.DiagnosticSession(0x01);
            }
            return n;
        });
        _rows.Clear();
        Log($"Ștergere reușită pe {cleared} ECU.");
        SetActionsEnabled(true);
    }

    private static int[] Candidates(bool is29) => is29
        ? Enumerable.Range(0x00, 0x41).ToArray()
        : new[] { 0x7E8, 0x7E9, 0x7EA, 0x7EB, 0x726, 0x72E, 0x760, 0x768 };

    private void SetConnected(bool c)
    {
        StatusDot.Fill = (SolidColorBrush)FindResource(c ? "Lime" : "Danger");
        StatusText.Text = c ? "Conectat" : "Deconectat";
        BtnConnect.IsEnabled = !c;
        BtnDisconnect.IsEnabled = c;
        BtnScan.IsEnabled = c;
        BtnClear.IsEnabled = c;
    }

    private void SetActionsEnabled(bool b)
    {
        BtnScan.IsEnabled = b;
        BtnClear.IsEnabled = b;
        BtnDisconnect.IsEnabled = b;
    }

    private void Log(string msg)
    {
        Dispatcher.Invoke(() =>
        {
            TxtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {msg}\n");
            TxtLog.CaretIndex = TxtLog.Text.Length;
        });
    }
}
