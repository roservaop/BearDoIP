using System.Windows;
using System.Windows.Controls;
using BearDoIP.Core;

namespace BearDoIP.Views;

public partial class ExpertView : UserControl, IFeatureView
{
    private readonly DiagContext _ctx;
    private EzsWindow? _ezs;
    private MonitorWindow? _mon;
    private ClassIdentWindow? _cid;

    public ExpertView(DiagContext ctx)
    {
        InitializeComponent();
        _ctx = ctx;
        _ctx.TraceLine += line =>
        {
            if (!Dispatcher.CheckAccess()) { Dispatcher.InvokeAsync(() => OnTrace(line)); return; }
            OnTrace(line);
        };
    }

    public void OnShown()
    {
        Append(SeedKey.SelfTest() ? "SeedKey: autotest OK" : "SeedKey: AUTOTEST PICAT");
        Append("SeedKey calculat: " + SeedKey.SelfTestComputed());
    }

    private void OnTrace(string line)
    {
        if (ChkTrace.IsChecked == true) Append("  · " + line);
    }

    private void Append(string s)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.InvokeAsync(() => Append(s)); return; }
        TxtOut.AppendText(s + "\n");
        TxtOut.ScrollToEnd();
    }

    private void Ezs_Click(object sender, RoutedEventArgs e)
    {
        if (_ezs != null) { _ezs.Activate(); return; }
        _ezs = new EzsWindow(_ctx);
        _ezs.Closed += (_, _) => _ezs = null;
        _ezs.Show();
    }

    private void Monitor_Click(object sender, RoutedEventArgs e)
    {
        if (_mon != null) { _mon.Activate(); return; }
        _mon = new MonitorWindow(_ctx);
        _mon.Closed += (_, _) => _mon = null;
        _mon.Show();
    }

    private void ClassIdent_Click(object sender, RoutedEventArgs e)
    {
        if (_cid != null) { _cid.Activate(); return; }
        _cid = new ClassIdentWindow(_ctx);
        _cid.Closed += (_, _) => _cid = null;
        _cid.Show();
    }
}
