using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using BearDoIP.Core;
using BearDoIP.Transport.J2534;
using Microsoft.Win32;

namespace BearDoIP.Views;

public partial class CanCaptureWindow : Window
{
    private CancellationTokenSource? _stop;
    private bool _closeRequested;

    private readonly DiagSession? _session;

    public CanCaptureWindow(DiagSession? session = null)
    {
        InitializeComponent();
        _session = session;
        var devices = J2534Registry.List();
        Device.ItemsSource = devices;
        int kts = devices.FindIndex(d => d.Name.Replace(" ", "").Contains("KTS560", StringComparison.OrdinalIgnoreCase));
        Device.SelectedIndex = kts >= 0 ? kts : 0;
        if (session?.Transport is J2534Transport connected)
        {
            Device.SelectedIndex = devices.FindIndex(d => d.Name == connected.Name);
            Device.IsEnabled = false;
            Status.Text = "Adaptor conectat: " + connected.Name + ". Diagnoza se reia automat după înregistrare.";
            return;
        }
        Start.IsEnabled = devices.Count > 0;
        Status.Text = devices.Count > 0 ? "Alege viteza corespunzătoare canalului conectat." : "Instalează driverul J2534 x86 al adaptorului.";
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_stop != null) return;
        var selectedDevice = Device.SelectedItem;
        try
        {
            var filter = CanIdFilter.Parse(Ids.Text);
            Directory.CreateDirectory(DataFiles.Recordings);
            var dialog = new SaveFileDialog { Filter = "Jurnal CAN (*.csv)|*.csv", DefaultExt = ".csv",
                InitialDirectory = DataFiles.Recordings, FileName = $"CAN_{DateTime.Now:yyyyMMdd_HHmmss}.csv" };
            if (dialog.ShowDialog(this) != true) return;
            if (File.Exists(dialog.FileName)) { Status.Text = "Alege un nume nou pentru înregistrare."; return; }
            uint baud = Convert.ToUInt32(((ComboBoxItem)Speed.SelectedItem).Tag);
            uint mode = Convert.ToUInt32(((ComboBoxItem)Format.SelectedItem).Tag);
            using var cancel = new CancellationTokenSource();
            _stop = cancel;
            Options.IsEnabled = Start.IsEnabled = false;
            Stop.IsEnabled = true;
            Counter.Text = "";
            Destination.Text = dialog.FileName;
            Status.Text = "Se deschide canalul CAN…";
            var progress = new Progress<CanCaptureStats>(p =>
            {
                if (_stop != cancel) return;
                Status.Text = p.Total == 0 ? "Recepție: niciun cadru observat." : "Recepție CAN (nu confirmă starea internă sleep).";
                Counter.Text = $"Salvate: {p.Frames:N0} / total: {p.Total:N0} · {p.Fps:F1} cadre/s · liniște: {p.LastFrameSeconds:F1} s · overflow: {p.Overflows}";
            });
            if (_session?.Transport is J2534Transport connected)
            {
                await _session.RunAsync(u =>
                {
                    try { connected.RecordCsv(baud, mode, dialog.FileName, cancel.Token, progress, filter); }
                    finally { u.ResetTarget(); }
                }, cancel.Token);
            }
            else if (selectedDevice is J2534Registry.Device driver)
                await Task.Run(() => CanCsvRecorder.Record(driver.DllPath, baud, mode, dialog.FileName, cancel.Token, progress, filter));
            else throw new IOException("Selectează un adaptor J2534.");
            Status.Text = "Înregistrare oprită. Fișierul CSV a fost salvat.";
        }
        catch (Exception ex) { Status.Text = "Eroare: " + ex.Message; }
        finally
        {
            _stop = null;
            Options.IsEnabled = Start.IsEnabled = true;
            Stop.IsEnabled = false;
            if (_closeRequested) Close();
        }
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => _stop?.Cancel();

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_stop == null) return;
        e.Cancel = true;
        _closeRequested = true;
        _stop.Cancel();
    }
}