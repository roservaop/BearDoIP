using System.Windows;
using System.Windows.Controls;
using BearDoIP.Core;
using BearDoIP.Modules;

namespace BearDoIP.Views;

public partial class ReportView : UserControl, IFeatureView
{
    private readonly DiagContext _ctx;

    public ReportView(DiagContext ctx)
    {
        InitializeComponent();
        _ctx = ctx;
    }

    public void OnShown()
    {
        TxtSummary.Text = $"VIN {(_ctx.Vin.Length == 0 ? "necunoscut" : _ctx.Vin)} · {_ctx.Ecus.Count} calculatoare · {_ctx.Dtcs.Count} coduri de eroare";
    }

    private ReportMeta Meta() => new(TxtClient.Text, TxtPlate.Text, TxtKm.Text, TxtTech.Text, TxtNotes.Text);

    private string BaseName() =>
        $"{ReportWriter.SafeName(TxtPlate.Text.Length > 0 ? TxtPlate.Text : _ctx.Vin)}_{DateTime.Now:yyyyMMdd_HHmm}";

    private void Html_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(DataFiles.Reports);
            var file = Path.Combine(DataFiles.Reports, $"raport_{BaseName()}.html");
            File.WriteAllText(file, ReportWriter.Html(_ctx, Meta()), System.Text.Encoding.UTF8);
            _ctx.Log("Raport salvat: " + file);
            DataFiles.OpenFile(file);
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Raport"); }
    }

    private void Csv_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(DataFiles.Reports);
            var file = Path.Combine(DataFiles.Reports, $"coduri_{BaseName()}.csv");
            File.WriteAllText(file, ReportWriter.DtcCsv(_ctx), new System.Text.UTF8Encoding(true));
            _ctx.Log("CSV salvat: " + file);
            DataFiles.OpenFile(file);
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Export CSV"); }
    }

    private void Folder_Click(object sender, RoutedEventArgs e) => DataFiles.OpenFolder(DataFiles.Reports);
}
