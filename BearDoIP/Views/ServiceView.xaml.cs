using System.Windows;
using System.Windows.Controls;
using BearDoIP.Core;
using BearDoIP.Modules;

namespace BearDoIP.Views;

/// <summary>Level-1 procedures (service resets + utilities) from Documents\BearDoIP\proceduri.</summary>
public partial class ServiceView : UserControl, IFeatureView
{
    private readonly DiagContext _ctx;
    private CancellationTokenSource? _cts;
    private readonly string _section;

    public ServiceView(DiagContext ctx, string section = "service")
    {
        _section = section;
        InitializeComponent();
        _ctx = ctx;
        _ctx.PropertyChanged += (_, _) => Refresh();
    }

    public void OnShown()
    {
        FillList();
        var prevAddr = (CmbEcu.SelectedItem as EcuInfo)?.Address;
        CmbEcu.Items.Clear();
        foreach (var e in _ctx.EcusOrDefault()) CmbEcu.Items.Add(e);
        var again = CmbEcu.Items.OfType<EcuInfo>().FirstOrDefault(e => e.Address == prevAddr);
        CmbEcu.SelectedItem = again ?? (CmbEcu.Items.Count > 0 ? CmbEcu.Items[0] : null);
        Refresh();
    }

    private void FillList()
    {
        var sel = (ListProc.SelectedItem as ProcedureDef)?.Id;
        var all = ChkAllBrands.IsChecked == true;
        var items = _ctx.Procedures.All
            .Where(p => _section == "service" ? p.Level == (int)AccessLevel.Nivel1 :
                p.Level == (int)AccessLevel.Nivel2 && p.Category == (_section == "actuators" ? "Verificări actuatori" : "Verificări adaptări"))
            .Where(p => all || p.Brand == "*" || p.Brand.Equals(_ctx.Profile.Brand, StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p.Category == "Resetări service" ? 0 : 1).ThenBy(p => p.Category).ThenBy(p => p.Title)
            .ToList();
        ListProc.ItemsSource = items;
        ListProc.SelectedItem = items.FirstOrDefault(p => p.Id == sel);
        var resets = items.Count(p => p.Category == "Resetări service");
        TxtCount.Text = $"{items.Count} proceduri · {resets} resetări service" +
                        (_ctx.Procedures.LoadErrors.Count > 0 ? $" · {_ctx.Procedures.LoadErrors.Count} fișiere cu erori" : "");
        if (_section != "service")
            TxtCount.Text = $"{items.Count} verificări · NUMAI CITIRE. Funcțiile active nu sunt activate.";
        else if (resets == 0)
            TxtCount.Text += "\nNu există încă resetări validate pentru acest profil — vezi _SABLON_procedura.json.";
    }

    private void Refresh()
    {
        var p = ListProc.SelectedItem as ProcedureDef;
        BtnRun.IsEnabled = _ctx.Session != null && p != null && _cts == null && p.Problems().Count == 0;
        BtnCancel.IsEnabled = _cts != null;
        BtnMonitor.IsEnabled = _cts == null && p != null && ServiceMonitorCatalog.Find(p.Id) != null;
        ListProc.IsEnabled = _cts == null;
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (ListProc != null) FillList();
    }

    private void Reload_Click(object sender, RoutedEventArgs e)
    {
        _ctx.Procedures.Reload();
        foreach (var err in _ctx.Procedures.LoadErrors) _ctx.Log("Proceduri: " + err);
        FillList();
        Refresh();
    }

    private void Folder_Click(object sender, RoutedEventArgs e) => DataFiles.OpenFolder(DataFiles.Procedures);

    private void ListProc_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ListProc.SelectedItem is not ProcedureDef p)
        {
            TxtTitle.Text = "Alege o procedură din listă";
            TxtSub.Text = TxtDesc.Text = "";
            ListPre.ItemsSource = ListSteps.ItemsSource = null;
            WarnBox.Visibility = Visibility.Collapsed;
            Refresh();
            return;
        }
        TxtTitle.Text = p.Title;
        TxtSub.Text = p.Subtitle + "   ·   " + Path.GetFileName(p.SourceFile);
        TxtDesc.Text = p.Description;
        ListPre.ItemsSource = p.Preconditions;
        ListSteps.ItemsSource = p.StepTexts.ToList();
        PanelEcu.Visibility = p.Ecu.Equals("ask", StringComparison.OrdinalIgnoreCase) ? Visibility.Visible : Visibility.Collapsed;

        var warn = new List<string>(p.Problems());
        if (!p.Validated && warn.Count == 0)
            warn.Add("Procedură NEVALIDATĂ: nu a fost confirmată pe vehicul. Rulează doar dacă știi exact ce face.");
        WarnBox.Visibility = warn.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        TxtWarn.Text = string.Join("\n", warn);
        Refresh();
    }

    private void ScrSim_Click(object sender, RoutedEventArgs e)
    {
        if (_cts != null) return;
        var w = new ScrSimulationWindow();
        if (Window.GetWindow(this) is { } owner) w.Owner = owner;
        w.ShowDialog();
    }

    private void Evidence_Click(object sender, RoutedEventArgs e)
    {
        if (_cts != null) return;
        var w = new ServiceEvidenceWindow();
        if (Window.GetWindow(this) is { } owner) w.Owner = owner;
        w.ShowDialog();
    }

    private void Monitor_Click(object sender, RoutedEventArgs e)
    {
        if (_cts != null || ListProc.SelectedItem is not ProcedureDef p ||
            ServiceMonitorCatalog.Find(p.Id) is not { } spec) return;
        var window = new ServiceMonitorWindow(_ctx, spec);
        if (Window.GetWindow(this) is { } owner) window.Owner = owner;
        window.ShowDialog();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx.Session is not { } s || ListProc.SelectedItem is not ProcedureDef p || _cts != null) return;

        if (p.Problems().Count != 0) return;
        int ecu;
        if (p.Ecu.Equals("ask", StringComparison.OrdinalIgnoreCase))
        {
            if (CmbEcu.SelectedItem is not EcuInfo sel) { MessageBox.Show("Alege calculatorul."); return; }
            ecu = sel.Address;
        }
        else ecu = ProcedureRunner.ResolveEcu(p.Ecu, _ctx, _ctx.DefaultEcu().Address);

        var pre = p.Preconditions.Count > 0 ? "Condiții:\n• " + string.Join("\n• ", p.Preconditions) + "\n\n" : "";
        var writes = p.Writes ? "Procedura MODIFICĂ date în calculator.\n\n" : "";
        var unval = p.Validated ? "" : "ATENȚIE: procedură nevalidată.\n\n";
        if (MessageBox.Show($"{p.Title}\nCalculator: 0x{ecu:X2}\n\n{pre}{writes}{unval}Continui?",
                "Confirmare procedură", MessageBoxButton.YesNo,
                p.Writes || !p.Validated ? MessageBoxImage.Warning : MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        if (ServiceMonitorCatalog.Find(p.Id) is { Ecu: 0x07E407EC } &&
            !ScrManualChecklist.Confirm(Window.GetWindow(this), _ctx, p.Id, "Verificare numai citire"))
            return;
        if (_ctx.Session != s) return;

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        Refresh();
        TxtOut.Clear();

        void Out(string line) => Dispatcher.InvokeAsync(() =>
        {
            TxtOut.AppendText(line + "\n");
            TxtOut.ScrollToEnd();
        });

        bool Ask(string q) => Dispatcher.Invoke(() =>
            MessageBox.Show(q, p.Title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes);

        try
        {
            var ok = await s.RunAsync(u => ProcedureRunner.Run(u, _ctx, p, ecu, Ask, Out, ct), ct);
            _ctx.Log($"Procedură „{p.Title}”: {(ok ? "reușită" : "nereușită")}.");
        }
        catch (OperationCanceledException) { Out("■ Oprită de utilizator."); }
        catch (Exception ex) { Out("Eroare: " + ex.Message); }
        finally
        {
            _cts.Dispose();
            _cts = null;
            Refresh();
        }
    }
}
