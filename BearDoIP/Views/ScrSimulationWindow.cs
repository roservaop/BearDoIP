using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using BearDoIP.Modules;
using BearDoIP.Core;
using System.IO;
using System.Globalization;

namespace BearDoIP.Views;

public sealed class ScrSimulationWindow : Window
{
    private readonly ComboBox scenario=new(){ItemsSource=Enum.GetValues<ScrSimScenario>(),SelectedIndex=0,Width=155};
    private readonly ComboBox fail=new(){ItemsSource=new[]{1,2,3,4,5},SelectedIndex=2,Width=65};
    private readonly CheckBox confirm=new(){Content="Confirm: test exclusiv offline, fără vehicul."};
    private readonly Button start=new(){Content="START SIMULARE",IsEnabled=false}, stop=new(){Content="STOP",IsEnabled=false};
    private readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap};
    private readonly TextBox log=new(){IsReadOnly=true,Height=150,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,TextWrapping=TextWrapping.Wrap};
    private readonly TextBlock[] rows=new TextBlock[5];
    private readonly Canvas graph=new(){Height=155,Background=new SolidColorBrush(Color.FromRgb(10,20,35)),ClipToBounds=true};
    private readonly List<double> samples=new();
    private CancellationTokenSource? cancel;
    private bool closing;
    public ScrSimulationWindow()
    {
        Title="BEAR V2.8 — SCR OM654 | SIMULARE OFFLINE";
        Width=800;Height=740;MinWidth=550;MinHeight=450;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Background=new SolidColorBrush(Color.FromRgb(19,38,61));Foreground=Brushes.White;
        var root=new StackPanel{Margin=new Thickness(18)};
        root.Children.Add(new TextBlock{Text="SCR OM654 — cinci etape",FontSize=24,FontWeight=FontWeights.SemiBold});
        root.Children.Add(new TextBlock{Text="SIMULARE: fără acces la KTS, CAN sau ECU. Datele și autorizarea sunt fictive. Nu efectuează resetare.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,10)});
        var options=new WrapPanel();options.Children.Add(new TextBlock{Text="Scenariu: ",VerticalAlignment=VerticalAlignment.Center});options.Children.Add(scenario);
        options.Children.Add(new TextBlock{Text=" Etapă eroare: ",VerticalAlignment=VerticalAlignment.Center});options.Children.Add(fail);root.Children.Add(options);
        root.Children.Add(confirm);
        var buttons=new WrapPanel{Margin=new Thickness(0,8,0,8)};buttons.Children.Add(start);buttons.Children.Add(stop);root.Children.Add(buttons);
        for(int i=0;i<5;i++){rows[i]=new TextBlock{Text=(i+1)+". "+ScrSimulationEngine.Labels[i]+" — în așteptare",Margin=new Thickness(0,4,0,4),TextWrapping=TextWrapping.Wrap};root.Children.Add(rows[i]);}
        root.Children.Add(status);root.Children.Add(new TextBlock{Text="Presiune sintetică (0–8 bar)"});root.Children.Add(graph);root.Children.Add(log);
        Content=new ScrollViewer{Content=root,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        confirm.Checked+=(_,_)=>start.IsEnabled=cancel==null;confirm.Unchecked+=(_,_)=>start.IsEnabled=false;
        start.Click+=Run;stop.Click+=(_,_)=>cancel?.Cancel();graph.SizeChanged+=(_,_)=>Draw();
        Closing+=(_,e)=>{if(cancel!=null){e.Cancel=true;closing=true;cancel.Cancel();}};
    }
    private void Draw()
    {
        graph.Children.Clear();if(samples.Count<2)return;
        var p=new Polyline{Stroke=Brushes.MediumTurquoise,StrokeThickness=2};
        double w=graph.ActualWidth,h=graph.ActualHeight;
        for(int i=0;i<samples.Count;i++)p.Points.Add(new Point(i*w/Math.Max(29,samples.Count-1),h-5-samples[i]*(h-10)/8));
        graph.Children.Add(p);
    }
    private async void Run(object sender,RoutedEventArgs args)
    {
        if(cancel!=null||confirm.IsChecked!=true)return;
        using var cts=new CancellationTokenSource();cancel=cts;start.IsEnabled=false;stop.IsEnabled=true;scenario.IsEnabled=fail.IsEnabled=confirm.IsEnabled=false;
        log.Clear();samples.Clear();Draw();var lines=new List<string>{"SIMULARE OFFLINE — NU ESTE RAPORT ECU"};
        for(int i=0;i<5;i++){rows[i].Foreground=Brushes.White;rows[i].Text=(i+1)+". "+ScrSimulationEngine.Labels[i]+" — în așteptare";}
        try{
            var result=await new ScrSimulationEngine().RunAsync((ScrSimScenario)scenario.SelectedItem,(int)fail.SelectedItem,true,ev=>{
                var line=DateTime.UtcNow.ToString("O")+" | "+ev.Step+" | "+ev.State+" | "+ev.Detail+(ev.Pressure is double v?" | "+v.ToString("F2",CultureInfo.InvariantCulture)+" bar":"");
                lines.Add(line);log.AppendText(line+"\n");log.ScrollToEnd();
                if(ev.Step>=1&&ev.Step<=5){var row=rows[ev.Step-1];row.Text=ev.Step+". "+ScrSimulationEngine.Labels[ev.Step-1]+" — "+ev.State;row.Foreground=ev.State==ScrSimState.Completed?Brushes.LightGreen:ev.State is ScrSimState.Failed or ScrSimState.Unknown or ScrSimState.Cancelled?Brushes.OrangeRed:Brushes.White;}
                if(ev.Pressure is double p){samples.Add(p);Draw();}
            },cts.Token);
            status.Text="SIM: "+result.State+" · "+result.Passed+"/5 · oprire "+(result.State==ScrSimState.Completed?"nu a fost necesară":result.StopConfirmed?"confirmată în simulator":"neconfirmată");
            lines.Add(status.Text);Directory.CreateDirectory(DataFiles.Reports);
            var path=System.IO.Path.Combine(DataFiles.Reports,"SCR_SIM_"+DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff")+"_"+Guid.NewGuid().ToString("N")[..8]+".txt");
            File.WriteAllLines(path,lines);status.Text+=" · Raport: "+path;
        }catch(Exception ex){status.Text="Eroare simulator: "+ex.Message;}
        finally{cancel=null;stop.IsEnabled=false;scenario.IsEnabled=fail.IsEnabled=confirm.IsEnabled=true;confirm.IsChecked=false;start.IsEnabled=false;if(closing)Close();}
    }
}
