using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using BearDoIP.Core;
using BearDoIP.Modules;
using BearDoIP.Uds;

namespace BearDoIP.Views;

public partial class DtcView : UserControl, IFeatureView
{
    private const string AllEcus = "Toate calculatoarele";
    private readonly DiagContext _ctx;
    private readonly ICollectionView _view;
    private CancellationTokenSource? _cts;

    public DtcView(DiagContext ctx)
    {
        InitializeComponent();
        _ctx = ctx;
        _view = CollectionViewSource.GetDefaultView(_ctx.Dtcs);
        _view.Filter = o => CmbFilter.SelectedItem is not EcuInfo e || (o is DtcEntry d && d.EcuAddress == e.Address);
        GridDtc.ItemsSource = _view;
        _ctx.PropertyChanged += (_, _) => Refresh();
        _ctx.Dtcs.CollectionChanged += (_, _) => Refresh();
    }

    public void OnShown()
    {
        var sel = CmbFilter.SelectedItem;
        CmbFilter.Items.Clear();
        CmbFilter.Items.Add(AllEcus);
        foreach (var e in _ctx.Ecus) CmbFilter.Items.Add(e);
        CmbFilter.SelectedItem = sel != null && CmbFilter.Items.Contains(sel) ? sel : AllEcus;
        Refresh();
    }

    private bool Busy => _cts != null;

    private void Refresh()
    {
        var connected = _ctx.Session != null;
        var n = _ctx.Dtcs.Count;
        var active = _ctx.Dtcs.Count(d => d.StateText.StartsWith("Activ"));
        TxtSummary.Text = n == 0 ? (connected ? $"0 coduri afișate · calculatoare citite: {_ctx.Ecus.Count(e => e.DtcCount.HasValue)}/{_ctx.Ecus.Count}" : "Neconectat")
            : $"{n} coduri · {active} active · {_ctx.Dtcs.Select(d => d.EcuAddress).Distinct().Count()} calculatoare";
        BtnRead.IsEnabled = BtnClearAll.IsEnabled = connected && !Busy && _ctx.Ecus.Count > 0;
        BtnClearSel.IsEnabled = connected && !Busy && CmbFilter.SelectedItem is EcuInfo;
        BtnStop.IsEnabled = Busy;
        var has = connected && !Busy && GridDtc.SelectedItem is DtcEntry;
        BtnFreeze.IsEnabled = BtnExt.IsEnabled = has;
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        _view.Refresh();
        Refresh();
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var txt = TxtAddr.Text.Trim().Replace("0x", "").Replace("0X", "");
        if (!int.TryParse(txt, System.Globalization.NumberStyles.HexNumber, null, out var addr) || addr <= 0 || addr > 0x7FF)
        {
            TxtProgress.Text = "Adresă invalidă — scrie în hex, ex. 0x58.";
            return;
        }
        if (_ctx.Ecus.Any(x => x.Address == addr)) { TxtProgress.Text = $"0x{addr:X2} este deja în listă."; return; }
        _ctx.Ecus.Add(new EcuInfo { Address = addr, Name = $"Calculator 0x{addr:X2}", State = "adăugat manual" });
        TxtProgress.Text = $"0x{addr:X2} adăugat. Apasă „Citește coduri”.";
        OnShown();
    }

    private async void Read_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx.Session == null || Busy) return;
        _cts = new CancellationTokenSource();
        Refresh();
        var progress = new Progress<ScanProgress>(p => TxtProgress.Text = p.Message);
        try
        {
            await DtcService.ReadAllAsync(_ctx, ChkInactive.IsChecked == true, progress, _cts.Token);
        }
        catch (OperationCanceledException) { TxtProgress.Text = "Oprit."; }
        catch (Exception ex) { _ctx.Log("Citire coduri: " + ex.Message); }
        finally
        {
            _cts.Dispose();
            _cts = null;
            OnShown();
        }
    }

    private async void ClearSelected_Click(object sender, RoutedEventArgs e)
    {
        if (CmbFilter.SelectedItem is not EcuInfo ecu) return;
        await ClearAsync(new List<EcuInfo> { ecu });
    }

    private async void ClearAll_Click(object sender, RoutedEventArgs e) => await ClearAsync(_ctx.Ecus.ToList());

    private async Task ClearAsync(List<EcuInfo> ecus)
    {
        if (_ctx.Session is not { } s || Busy) return;
        var what = ecus.Count == 1 ? ecus[0].Display : $"{ecus.Count} calculatoare";
        if (MessageBox.Show(
                $"Se șterg codurile de eroare din: {what}.\n\nCondiții: contact pus, motor oprit.\nCodurile active vor reapărea dacă defectul persistă.\n\nContinui?",
                "Ștergere coduri", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        Refresh();
        int ok = 0;
        try
        {
            foreach (var ecu in ecus)
            {
                ct.ThrowIfCancellationRequested();
                TxtProgress.Text = "Șterg: " + ecu.Display;
                var r = await s.RunAsync(u => { u.Select(ecu.Address); return DtcService.Clear(u); }, ct);
                if (r.Positive) ok++;
                _ctx.Log($"Ștergere {ecu.Display}: {r.Describe()}{DtcService.ClearHint(r)}");
            }
            TxtProgress.Text = $"Ștergere reușită pe {ok}/{ecus.Count} calculatoare. Recitesc…";
            await Task.Delay(800, ct);
            await DtcService.ReadAllAsync(_ctx, ChkInactive.IsChecked == true, null, ct);
            TxtProgress.Text = $"Ștergere reușită pe {ok}/{ecus.Count}. Recitire: {_ctx.Ecus.Count(e => e.DtcCount.HasValue)}/{_ctx.Ecus.Count} ECU, {_ctx.Dtcs.Count} coduri afișate.";
        }
        catch (OperationCanceledException) { TxtProgress.Text = "Oprit."; }
        catch (Exception ex) { _ctx.Log("Ștergere: " + ex.Message); }
        finally
        {
            _cts.Dispose();
            _cts = null;
            OnShown();
        }
    }

    private void GridDtc_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GridDtc.SelectedItem is DtcEntry d)
        {
            TxtCode.Text = d.Ftb.Length > 0 ? $"{d.Code}-{d.Ftb}" : d.Code;
            TxtDesc.Text = d.Description;
            TxtFtb.Text = d.Ftb.Length > 0 ? $"Tip defect {d.Ftb}: {d.FtbText}   ·   {d.EcuText}" : d.EcuText;
            TxtBits.Text = d.ViaObd
                ? "Citit prin OBD (mod 03/07) — fără octet de status."
                : $"{d.StateText}  (0x{d.Status:X2})\n" + string.Join("\n", DtcCodec.StatusBits(d.Status));
            TxtDetail.Text = "";
        }
        Refresh();
    }

    private async void Freeze_Click(object sender, RoutedEventArgs e) =>
        await Detail((u, d) => DtcService.ReadFreezeFrame(u, d));

    private async void Ext_Click(object sender, RoutedEventArgs e) =>
        await Detail((u, d) => DtcService.ReadExtended(u, d));

    private async Task Detail(Func<UdsClient, DtcEntry, string> read)
    {
        if (_ctx.Session is not { } s || GridDtc.SelectedItem is not DtcEntry d) return;
        TxtDetail.Text = "Citesc…";
        try { TxtDetail.Text = await s.RunAsync(u => { u.Select(d.EcuAddress); return read(u, d); }); }
        catch (Exception ex) { TxtDetail.Text = "Eroare: " + ex.Message; }
    }
}
