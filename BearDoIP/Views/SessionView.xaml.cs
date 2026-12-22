using System.Threading;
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
    private CancellationTokenSource? _cts;
    private int _reqId = 0x607;
    private int _respId = 0x587;
    private bool _open;
    private bool _tickBusy;

    public SessionView(DiagContext ctx)
    {
        InitializeComponent();
        _ctx = ctx;
        _keepAlive.Tick += KeepAlive_Tick;
        Unloaded += (_, _) => { _keepAlive.Stop(); _cts?.Cancel(); };
    }

    public void OnShown()
    {
        var sel = CmbEcu.SelectedItem as EcuInfo;
        CmbEcu.Items.Clear();
        foreach (var e in _ctx.EcusOrDefault()) CmbEcu.Items.Add(e);

        var immobiliser = _ctx.Ecus.FirstOrDefault(e =>
            (EcuRoles.Describe(e.SystemName) ?? "").Contains("imobilizator", StringComparison.OrdinalIgnoreCase) ||
            e.Name.Contains("imobilizator", StringComparison.OrdinalIgnoreCase));

        CmbEcu.SelectedItem = immobiliser
            ?? (sel != null && CmbEcu.Items.Contains(sel) ? sel : (CmbEcu.Items.Count > 0 ? CmbEcu.Items[0] : null));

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
        TxtState.Text = open ? "Sesiune extinsă ACTIVĂ, EZS deblocat" : "Sesiune închisă";
        TxtState.Foreground = new SolidColorBrush(open ? Color.FromRgb(0x2E, 0x8B, 0xFF) : Color.FromRgb(0xD0, 0xD4, 0xDA));
    }

    private void Out(string line)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.InvokeAsync(() => Out(line)); return; }
        TxtOut.AppendText($"[{DateTime.Now:HH:mm:ss}] {line}\n");
        TxtOut.ScrollToEnd();
    }

    /// <summary>ID-uri de cerere/răspuns pentru adresa aleasă: pereche 11 biți sau 29 biți.</summary>
    private static (int Req, int Resp) Ids(bool is29, int address)
    {
        if (is29)
        {
            var sa = address & 0xFF;
            return (unchecked((int)(0x18DA00F1u | (uint)(sa << 8))), unchecked((int)(0x18DAF100u | (uint)sa)));
        }
        if (address > 0xFFFF) return (address >> 16, address & 0xFFFF);
        return (address + 0x80, address);
    }

    private async void Open_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx.Session is not { } s) return;
        if (CmbEcu.SelectedItem is not EcuInfo ecu) { MessageBox.Show("Alege calculatorul."); return; }

        var ids = Ids(s.Is29, ecu.Address);
        _reqId = ids.Req;
        _respId = ids.Resp;

        BtnOpen.IsEnabled = false;
        _cts = new CancellationTokenSource();
        try
        {
            Out($"EZS: cerere 0x{_reqId:X3}, răspuns 0x{_respId:X3}");
            var ok = await EzsUnlock.RunAsync(s, _reqId, _respId, Out, _cts.Token);

            if (!ok) { Out("Deblocarea a eșuat."); _cts.Cancel(); Refresh(); return; }

            _open = true;
            _keepAlive.Start();
            SetLed(true);
            Out("EZS DEBLOCAT. Sesiunea se menține cu TesterPresent la 2 s.");
            _ctx.Log("EZS: DEBLOCAT din fereastra de sesiune");
        }
        catch (OperationCanceledException) { Out("Anulat."); }
        catch (Exception ex) { Out("Eroare: " + ex.Message); }
        Refresh();
    }

    private async void Close_Click(object sender, RoutedEventArgs e)
    {
        _keepAlive.Stop();
        var cts = _cts;
        _cts = null;
        if (_ctx.Session is { } s)
        {
            try { await EzsUnlock.TxAsync(s, _reqId, new byte[] { 0x10, 0x01 }, 12, CancellationToken.None); }
            catch { }
        }
        if (cts != null) { try { cts.Cancel(); } catch { } }
        Out("Sesiune extinsă închisă (10 01).");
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
        try { await EzsUnlock.TesterPresentAsync(s, _reqId, CancellationToken.None); }
        catch { }
        finally { _tickBusy = false; }
    }
}
