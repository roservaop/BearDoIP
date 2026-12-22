using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BearDoIP.Core;
using BearDoIP.Modules;

namespace BearDoIP.Views;

public partial class SessionView : UserControl, IFeatureView
{
    private readonly DiagContext _ctx;
    private readonly DispatcherTimer _keepAlive = new() { Interval = TimeSpan.FromSeconds(2) };
    private bool _open;
    private bool _tickBusy;

    public SessionView(DiagContext ctx)
    {
        InitializeComponent();
        _ctx = ctx;
        _keepAlive.Tick += KeepAlive_Tick;
        Unloaded += (_, _) => _keepAlive.Stop();
    }

    public void OnShown()
    {
        var sel = CmbEcu.SelectedItem as EcuInfo;
        CmbEcu.Items.Clear();
        foreach (var e in _ctx.EcusOrDefault()) CmbEcu.Items.Add(e);
        CmbEcu.SelectedItem = sel != null && CmbEcu.Items.Contains(sel)
            ? sel
            : (CmbEcu.Items.Count > 0 ? CmbEcu.Items[0] : null);
        if (_ctx.Session == null) CloseLocal();
        Refresh();
    }

    private void Refresh()
    {
        var connected = _ctx.Session != null;
        BtnOpen.IsEnabled = connected && !_open;
        BtnClose.IsEnabled = connected && _open;
        CmbEcu.IsEnabled = connected && !_open;
    }

    private void SetLed(bool open)
    {
        Led.Fill = new SolidColorBrush(open ? Color.FromRgb(0x2E, 0x8B, 0xFF) : Color.FromRgb(0x6B, 0x72, 0x80));
        TxtState.Text = open ? "Sesiune extinsă ACTIVĂ" : "Sesiune închisă";
        TxtState.Foreground = new SolidColorBrush(open ? Color.FromRgb(0x2E, 0x8B, 0xFF) : Color.FromRgb(0xD0, 0xD4, 0xDA));
    }

    private void Out(string line)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.InvokeAsync(() => Out(line)); return; }
        TxtOut.AppendText($"[{DateTime.Now:HH:mm:ss}] {line}\n");
        TxtOut.ScrollToEnd();
    }

    private async void Open_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx.Session is not { } s) return;
        if (CmbEcu.SelectedItem is not EcuInfo ecu) { MessageBox.Show("Alege calculatorul."); return; }

        BtnOpen.IsEnabled = false;
        try
        {
            var ok = await s.RunAsync(u =>
            {
                u.Select(ecu.Address);
                var ses = u.DiagnosticSession(3);
                Out($"Sesiune extinsă 0x10 03: {ses.Describe()}");
                if (!ses.Positive) return false;
                return SecurityService.Unlock(u, _ctx.Security, ecu.Address, 0x39, Out);
            });

            if (!ok) { Out("Deschiderea sesiunii a eșuat."); Refresh(); return; }

            _open = true;
            _keepAlive.Start();
            SetLed(true);
            Out("Sesiune ACTIVĂ. Se menține cu TesterPresent la 2 s.");
        }
        catch (Exception ex) { Out("Eroare: " + ex.Message); }
        Refresh();
    }

    private async void Close_Click(object sender, RoutedEventArgs e)
    {
        _keepAlive.Stop();
        if (_ctx.Session is { } s && CmbEcu.SelectedItem is EcuInfo ecu)
        {
            try { await s.RunAsync(u => { u.Select(ecu.Address); return u.DiagnosticSession(1); }); }
            catch { }
        }
        Out("Sesiune extinsă închisă.");
        CloseLocal();
        Refresh();
    }

    private void CloseLocal()
    {
        _open = false;
        _keepAlive.Stop();
        SetLed(false);
    }

    private async void KeepAlive_Tick(object? sender, EventArgs e)
    {
        if (!_open || _tickBusy || _ctx.Session is not { } s) return;
        _tickBusy = true;
        try { await s.RunAsync(u => u.TesterPresent(800)); }
        catch { }
        finally { _tickBusy = false; }
    }
}
