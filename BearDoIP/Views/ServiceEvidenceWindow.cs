using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using BearDoIP.Modules;
using BearDoIP.Core;
using System.Text;

namespace BearDoIP.Views;

public sealed class ServiceEvidenceWindow : Window
{
    private readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap};
    private readonly DataGrid grid=new(){AutoGenerateColumns=true,IsReadOnly=true,CanUserAddRows=false,Height=245};
    private readonly TextBox details=new(){IsReadOnly=true,TextWrapping=TextWrapping.Wrap,Height=175,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    private readonly Button load=new(){Content="Importă CSV CAN (unul sau mai multe)"};
    private readonly Button save=new(){Content="Salvează raport TXT",IsEnabled=false};
    private string report="";
    public ServiceEvidenceWindow()
    {
        Title="BEAR V2.7 – verificare capturi Xentry (offline)";
        Width=950;Height=690;MinWidth=650;MinHeight=450;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Background=new SolidColorBrush(Color.FromRgb(19,38,61));Foreground=Brushes.White;
        var body=new StackPanel{Margin=new Thickness(18)};
        body.Children.Add(new TextBlock{Text="SCR OM654 · ASSYST IC907",FontSize=23,FontWeight=FontWeights.SemiBold});
        body.Children.Add(new TextBlock{Text="OFFLINE – doar analiză de răspunsuri din CSV; nu trimite comenzi către vehicul. Nu confirmă dispariția avertizării sau reparația fizică.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,12)});
        var buttons=new WrapPanel{Margin=new Thickness(0,0,0,10)};
        buttons.Children.Add(load);save.Margin=new Thickness(8,0,0,0);buttons.Children.Add(save);body.Children.Add(buttons);
        body.Children.Add(status);body.Children.Add(grid);body.Children.Add(details);
        Content=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        status.Text="Selectează capturile originale BEAR efectuate în timpul procedurii Xentry.";
        load.Click+=Load;save.Click+=Save;
    }
    private async void Load(object sender,RoutedEventArgs e)
    {
        var dlg=new OpenFileDialog{Filter="Capturi CAN BEAR (*.csv)|*.csv",Multiselect=true};
        if(dlg.ShowDialog(this)!=true)return;
        load.IsEnabled=save.IsEnabled=false;report="";grid.ItemsSource=null;details.Clear();
        status.Text="Analiză offline…";
        try
        {
            var data=await Task.Run(()=>{var a=new ServiceEvidence();foreach(var path in dlg.FileNames)a.ReadCsv(path,CancellationToken.None);return a;});
            grid.ItemsSource=data.ScrRows;
            int found=data.ScrRows.Count(x=>x.Completari>0);
            var sb=new StringBuilder();
            sb.AppendLine("BEAR V2.7 – raport de analiză offline");
            sb.AppendLine("Fișiere: "+string.Join("; ",dlg.FileNames.Select(System.IO.Path.GetFileName)));
            sb.AppendLine($"Cadre: {data.Frames:N0}; invalide: {data.Invalid:N0}");
            sb.AppendLine($"SCR: {found}/5 etape cu model de răspuns final observat; răspunsuri negative (fără pending): {data.ScrNegative}.");
            foreach(var row in data.ScrRows)sb.AppendLine($"{row.Etapa}: {row.Raspunsuri} răspunsuri; {row.Completari} modele finale. {row.Observatie}");
            sb.AppendLine($"ASSYST: răspunsuri 00 00: {data.AssystPositive}; alte stări: {data.AssystOther}; confirmări suplimentare: {data.AssystSecondPositive}.");
            sb.AppendLine("Interpretarea stărilor este bazată pe capturi, nu pe definiții OEM complete. Verifică raportul Xentry, DTC-urile și starea vehiculului. Numărul de răspunsuri nu înseamnă numărul de teste distincte.");
            report=sb.ToString();details.Text=report;status.Text=$"Analiză completă · {found}/5 etape SCR cu model final observat";save.IsEnabled=true;
        }
        catch(Exception ex){status.Text="Eroare: "+ex.Message;}
        finally{load.IsEnabled=true;}
    }
    private void Save(object sender,RoutedEventArgs e)
    {
        if(report.Length==0)return;
        try
        {
            Directory.CreateDirectory(DataFiles.Reports);
            var d=new SaveFileDialog{Filter="Raport text (*.txt)|*.txt",FileName="verificare_service_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".txt",InitialDirectory=DataFiles.Reports};
            if(d.ShowDialog(this)==true){File.WriteAllText(d.FileName,report,new UTF8Encoding(true));status.Text="Raport salvat: "+d.FileName;}
        }
        catch(Exception ex){status.Text="Eroare salvare: "+ex.Message;}
    }
}
