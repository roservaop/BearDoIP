using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Text;
using BearDoIP.Core;
using BearDoIP.Modules;

namespace BearDoIP.Views;

/// <summary>Operator attestations only; never substitutes for ECU authorization or enables writes.</summary>
public sealed class ScrManualChecklist : Window
{
    private static readonly string[] Conditions =
    [
        "Temperatura exterioară > 0 °C",
        "Motor oprit — 0 RPM",
        "Contact pus",
        "Autorizarea pornirii verificată de operator (distinctă de accesul securizat la diagnoză)",
        "Temperatura gazelor de evacuare > 0 °C",
        "Temperatura din recipientul AdBlue > 0 °C",
        "Vehicul staționar — 0 km/h, asigurat împotriva deplasării",
        "Tensiunea bateriei > 11 V și alimentarea stabilă",
        "Ceilalți testeri activi deconectați"
    ];

    private ScrManualChecklist(string activity)
    {
        Title="SCR OM654 — confirmare manuală";
        Width=690; Height=600; MinWidth=480; MinHeight=400;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Background=new SolidColorBrush(Color.FromRgb(19,38,61)); Foreground=Brushes.White;
        var root=new DockPanel{Margin=new Thickness(18)};
        var buttons=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,12,0,0)};
        DockPanel.SetDock(buttons,Dock.Bottom);root.Children.Add(buttons);
        var ok=new Button{Content="Confirmă și continuă",IsEnabled=false,IsDefault=true};
        var no=new Button{Content="Anulează",IsCancel=true,Margin=new Thickness(8,0,0,0)};
        buttons.Children.Add(ok);buttons.Children.Add(no);
        var body=new StackPanel();
        body.Children.Add(new TextBlock{Text=activity,FontSize=22,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap});
        body.Children.Add(new TextBlock{Text="Bifează fiecare condiție după ce ai verificat-o. Pragurile sunt propuse de operator, nu limite OEM confirmate. Confirmarea nu autorizează accesul securizat și nu pornește niciun actuator.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,16)});
        var checks=new List<CheckBox>();
        foreach(var condition in Conditions)
        {
            var c=new CheckBox{IsChecked=false,Content=new TextBlock{Text=condition,TextWrapping=TextWrapping.Wrap},Margin=new Thickness(0,5,0,5)};
            checks.Add(c);body.Children.Add(c);
            c.Checked+=(_,_)=>ok.IsEnabled=checks.All(x=>x.IsChecked==true);
            c.Unchecked+=(_,_)=>ok.IsEnabled=false;
        }
        ok.Click+=(_,_)=>{if(checks.All(x=>x.IsChecked==true))DialogResult=true;};
        root.Children.Add(new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        Content=root;
    }

    public static bool Confirm(Window? owner,DiagContext ctx,string procedure,string activity)
    {
        var session=ctx.Session;var vin=ctx.Vin;
        if(session==null)return false;
        var dialog=new ScrManualChecklist(activity);
        if(owner!=null)dialog.Owner=owner;
        if(dialog.ShowDialog()!=true)return false;
        if(ctx.Session!=session || ctx.Vin!=vin)return false;
        try
        {
            Directory.CreateDirectory(DataFiles.Reports);
            var file=System.IO.Path.Combine(DataFiles.Reports,"SCR_confirmare_manuala_"+DateTime.Now.ToString("yyyyMMdd_HHmmss_fff")+"_"+Guid.NewGuid().ToString("N")[..8]+".txt");
            using var writer=new StreamWriter(new FileStream(file,FileMode.CreateNew,FileAccess.Write),new UTF8Encoding(true));
            writer.WriteLine("BEAR — DECLARAȚIE OPERATOR. Nu este o citire ECU.");
            writer.WriteLine("UTC: "+DateTime.UtcNow.ToString("O"));
            writer.WriteLine("VIN: "+vin);
            writer.WriteLine("Procedură: "+procedure);
            writer.WriteLine("Activitate: "+activity);
            foreach(var condition in Conditions)writer.WriteLine("[CONFIRMAT MANUAL] "+condition);
            writer.WriteLine("Nu reprezintă autorizare de diagnoză, criterii OEM validate sau rezultat de resetare.");
            ctx.Log("SCR: condiții confirmate manual; fișă: "+file);
            return true;
        }
        catch(Exception ex)
        {
            MessageBox.Show("Nu s-a putut salva confirmarea manuală: "+ex.Message,"BEAR",MessageBoxButton.OK,MessageBoxImage.Warning);
            return false;
        }
    }
}
