using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using BearDoIP.Core;
using BearDoIP.Modules;

namespace BearDoIP.Views;

/// <summary>Separate bounded read-only monitoring window. Never starts or stops ECU actuators.</summary>
public sealed class ServiceMonitorWindow : Window
{
    private readonly DiagContext ctx;
    private readonly MonitorSpec spec;
    private readonly ComboBox metric = new(), phase = new(), duration = new();
    private readonly CheckBox demo = new() { Content = "Simulare offline (fără comunicație cu vehiculul)" };
    private readonly Button start = new() { Content = "START CITIRE" }, stop = new() { Content = "STOP CITIRE", IsEnabled = false };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap },
        current = new() { FontSize = 25 }, summary = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Canvas canvas = new() { Height = 250, Background = new SolidColorBrush(Color.FromRgb(14,26,43)), ClipToBounds = true };
    private readonly DataGrid table = new() { IsReadOnly = true, AutoGenerateColumns = true, Height = 195, CanUserAddRows = false };
    private readonly List<Sample> samples = new();
    private CancellationTokenSource? cancel;
    private bool closeRequested;
    private string? lastFile;
    private sealed record Sample(double Seconds, int Index, double? Value, string Raw, string Status);
    public sealed record MetricRow(string Parametru, string Valoare, string Min, string Max, int Citiri, int Erori);
    public ServiceMonitorWindow(DiagContext context, MonitorSpec definition)
    {
        ctx = context; spec = definition;
        Title = "BEAR V2.6 – " + spec.Title; Width = 900; Height = 770; MinWidth = 640; MinHeight = 500;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(19,38,61)); Foreground = Brushes.White;
        var root = new DockPanel { Margin = new Thickness(18) };
        var head = new StackPanel();
        DockPanel.SetDock(head,Dock.Top); root.Children.Add(head);
        head.Children.Add(new TextBlock { Text=spec.Title, FontSize=23, FontWeight=FontWeights.SemiBold, TextWrapping=TextWrapping.Wrap });
        head.Children.Add(new TextBlock { Text="NUMAI CITIRE · Nu pornește pompa, nu comandă injectoare și nu resetează ECU. Parametrii TEST sunt experimentali.", TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,5,0,10) });
        var opts = new WrapPanel();
        head.Children.Add(opts);
        metric.ItemsSource=spec.Metrics; metric.SelectedIndex=0; metric.Width=300;
        phase.ItemsSource=new[]{"Verificare","Înainte","După"}; phase.SelectedIndex=0; phase.Width=110;
        duration.ItemsSource=new[]{10,30,60}; duration.SelectedIndex=1; duration.Width=65;
        opts.Children.Add(new TextBlock { Text="Parametru grafic", VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(0,0,8,0) });
        opts.Children.Add(metric);
        opts.Children.Add(new TextBlock { Text="Etapă", VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(12,0,6,0) });
        opts.Children.Add(phase);
        opts.Children.Add(new TextBlock { Text="Secunde", VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(12,0,6,0) });
        opts.Children.Add(duration);
        head.Children.Add(demo); demo.IsChecked=ctx.Session==null;
        var buttons=new WrapPanel { Margin=new Thickness(0,8,0,8) };head.Children.Add(buttons);
        buttons.Children.Add(start); stop.Margin=new Thickness(8,0,0,0); buttons.Children.Add(stop);
        var open=new Button { Content="Deschide CSV", Margin=new Thickness(8,0,0,0) };
        open.Click += (_,_) => { if(lastFile!=null && File.Exists(lastFile)) DataFiles.OpenFile(lastFile); }; buttons.Children.Add(open);
        head.Children.Add(status); head.Children.Add(current); head.Children.Add(summary);
        var body=new StackPanel(); body.Children.Add(canvas); body.Children.Add(table);
        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility=ScrollBarVisibility.Auto, Content=body });
        Content=root;
        start.Click += Start_Click; stop.Click += (_,_)=>cancel?.Cancel();
        metric.SelectionChanged += (_,_)=>RefreshGraph(); canvas.SizeChanged += (_,_)=>RefreshGraph();
        Closing += (_,e)=>{if(cancel!=null){e.Cancel=true;closeRequested=true;cancel.Cancel();}};
        status.Text="Alege etapa și durata. Pentru măsurători reale, deconectează ceilalți testeri activi.";
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if(cancel!=null) return;
        bool simulated=demo.IsChecked==true;
        var session=ctx.Session; string vin=ctx.Vin;
        if(!simulated && (session==null || session.Kind!=TransportKind.J2534 || session.Is29 ||
           ctx.Profile.Brand!="Mercedes-Benz" || !W907Identity.IsKnownVin(vin)))
        { status.Text="Necesită KTS/J2534, profil CAN 11 biți și VIN W907 recunoscut. Sau alege simulare."; return; }
        if(!simulated && spec.Ecu==0x07E407EC)
        {
            if(!ScrManualChecklist.Confirm(this,ctx,spec.Id,"Monitorizare numai citire"))return;
            if(ctx.Session!=session || ctx.Vin!=vin){status.Text="Sesiunea s-a schimbat; confirmă din nou.";return;}
        }
        else if(!simulated && MessageBox.Show(this,"Vehicul staționar, tensiune stabilă, ceilalți testeri activi deconectați? Doar citire, fără acționări.", "Confirmare monitorizare",MessageBoxButton.YesNo)!=MessageBoxResult.Yes) return;
        int seconds=duration.SelectedItem is int n?n:30;
        string step=phase.SelectedItem as string ?? "Verificare";
        samples.Clear(); RefreshGraph(); lastFile=null;
        using var cts=new CancellationTokenSource(); cancel=cts;
        start.IsEnabled=demo.IsEnabled=phase.IsEnabled=duration.IsEnabled=false; stop.IsEnabled=true;
        var ct=cts.Token;
        status.Text=simulated?"SIMULARE – date sintetice, nu date vehicul.":"Verificare identitate ECU înainte de citire…";
        // Progress uses the WPF dispatcher; drain queued samples after worker completion.
        var progress=new Progress<Sample[]>(batch=> { samples.AddRange(batch); RefreshGraph(); });
        try
        {
            Directory.CreateDirectory(DataFiles.Recordings);
            var file=System.IO.Path.Combine(DataFiles.Recordings,$"service_{spec.Id}_{(simulated?"SIM":ReportWriter.SafeName(vin))}_{DateTime.Now:yyyyMMdd_HHmmss_fff}.csv");
            lastFile=file;
            if(simulated) await Task.Run(()=>Record(null,file,step,vin,seconds,true,progress,ct),ct);
            else await session!.RunAsync(u=>
            {
                ct.ThrowIfCancellationRequested();
                if(!u.TrySelect(spec.Ecu,_=>{})) throw new IOException("Selecție ECU nereușită.");
                if(!W907Identity.Matches(u.ReadDidData(0xF100,1000),spec.Variant))
                    throw new IOException("Identitatea ECU nu corespunde. Citirea a fost blocată.");
                Record(did=>u.ReadDidData(did,800),file,step,vin,seconds,false,progress,ct);
                return true;
            },ct);
            status.Text=(simulated?"SIMULARE finalizată. ":"Citire finalizată. ")+"Nu reprezintă confirmarea unei resetări sau a unei reparații.";
        }
        catch(OperationCanceledException){status.Text="Citire oprită. Datele obținute până acum sunt păstrate.";}
        catch(Exception ex){status.Text="Citire întreruptă: "+ex.Message;}
        finally
        {
            await Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.Background);
            cancel=null; start.IsEnabled=demo.IsEnabled=phase.IsEnabled=duration.IsEnabled=true;stop.IsEnabled=false;
            RefreshGraph(); if(closeRequested)Close();
        }
    }

    private void Record(Func<int,byte[]?>? read,string file,string phaseName,string vin,int seconds,bool simulated,IProgress<Sample[]> progress,CancellationToken ct)
    {
        using var writer=new StreamWriter(new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.Read),new System.Text.UTF8Encoding(true));
        writer.WriteLine("utc,elapsed_s,mode,vin,procedure,phase,ecu,variant,did,parameter,unit,value,raw,status");
        writer.Flush(); var timer=Stopwatch.StartNew(); int emptyCycles=0;
        while(timer.Elapsed.TotalSeconds<seconds)
        {
            ct.ThrowIfCancellationRequested(); var batch=new List<Sample>();
            for(int i=0;i<spec.Metrics.Count;i++)
            {
                ct.ThrowIfCancellationRequested(); if(timer.Elapsed.TotalSeconds>=seconds)break;
                var m=spec.Metrics[i]; byte[]? data=null; double? value;
                if(simulated)
                {
                    // Synthetic display test, not a normative pressure or operating target.
                    value=(i+1)*1.5+Math.Sin(timer.Elapsed.TotalSeconds*.8+i)*.4;
                }
                else {data=read!(m.Did);value=m.Decode(data);}
                var raw=data==null?"":Convert.ToHexString(data);
                var state=simulated?"SIMULAT":value.HasValue?"CITIT":"FĂRĂ VALOARE";
                var sample=new Sample(timer.Elapsed.TotalSeconds,i,value,raw,state);batch.Add(sample);
                string Q(string s)=>ReportWriter.Csv(s);
                writer.WriteLine(string.Join(",",DateTime.UtcNow.ToString("O"),sample.Seconds.ToString("F3",CultureInfo.InvariantCulture),
                    simulated?"SIM":"LIVE",Q(simulated?"SIMULAT":vin),Q(spec.Id),Q(phaseName),spec.Ecu.ToString("X"),spec.Variant,
                    m.Did.ToString("X4"),Q(m.Name),Q(m.Unit),value?.ToString("G17",CultureInfo.InvariantCulture)??"",raw,Q(state)));
            }
            writer.Flush(); if(batch.Count==0)break; progress.Report(batch.ToArray());
            emptyCycles=batch.Any(x=>x.Value.HasValue)?0:emptyCycles+1;
            if(emptyCycles>=3) throw new IOException("Trei cicluri fără valori; verifică legătura și condițiile ECU.");
            if(ct.WaitHandle.WaitOne(500))ct.ThrowIfCancellationRequested();
        }
    }

    private static string Format(double? v)=>v.HasValue?v.Value.ToString("0.###",CultureInfo.CurrentCulture):"—";
    private void RefreshGraph()
    {
        if(metric.SelectedIndex<0)return;
        int index=metric.SelectedIndex;
        var data=samples.Where(x=>x.Index==index).ToList();
        var values=data.Where(x=>x.Value.HasValue).Select(x=>x.Value!.Value).ToArray();
        current.Text=spec.Metrics[index].Label+"   "+Format(data.LastOrDefault()?.Value);
        summary.Text=$"Min {Format(values.Length>0?values.Min():null)} · Max {Format(values.Length>0?values.Max():null)} · Eșantioane valide {values.Length}/{data.Count}";
        table.ItemsSource=spec.Metrics.Select((m,i)=>{
            var rows=samples.Where(x=>x.Index==i).ToList();var vs=rows.Where(x=>x.Value.HasValue).Select(x=>x.Value!.Value).ToArray();
            return new MetricRow(m.Label,Format(rows.LastOrDefault()?.Value),Format(vs.Length>0?vs.Min():null),Format(vs.Length>0?vs.Max():null),vs.Length,rows.Count-vs.Length);
        }).ToList();
        canvas.Children.Clear();
        double w=canvas.ActualWidth,h=canvas.ActualHeight;
        if(w<100||h<80||values.Length==0)return;
        double min=values.Min(),max=values.Max();if(max-min<1e-9){min-=.5;max+=.5;}
        double xmax=Math.Max(1,data.Max(x=>x.Seconds)),left=62,right=w-15,top=15,bottom=h-28;
        for(int i=0;i<=4;i++){
            double y=top+(bottom-top)*i/4;
            canvas.Children.Add(new Line{X1=left,Y1=y,X2=right,Y2=y,Stroke=Brushes.SlateGray,Opacity=.35});
            var label=new TextBlock{Text=Format(max-(max-min)*i/4),Foreground=Brushes.LightGray,FontSize=11};
            Canvas.SetLeft(label,2);Canvas.SetTop(label,y-7);canvas.Children.Add(label);
            var xt=new TextBlock{Text=(xmax*i/4).ToString("0.0")+" s",Foreground=Brushes.LightGray,FontSize=10};
            Canvas.SetLeft(xt,left+(right-left)*i/4-8);Canvas.SetTop(xt,bottom+5);canvas.Children.Add(xt);
        }
        Polyline? line=null;
        foreach(var s in data)
        {
            if(!s.Value.HasValue){line=null;continue;}
            if(line==null){line=new Polyline{Stroke=Brushes.Turquoise,StrokeThickness=2};canvas.Children.Add(line);}
            double x=left+(right-left)*s.Seconds/xmax,y=bottom-(bottom-top)*(s.Value.Value-min)/(max-min);
            line.Points.Add(new Point(x,y));
            if(line.Points.Count==1){var dot=new Ellipse{Width=4,Height=4,Fill=Brushes.Turquoise};Canvas.SetLeft(dot,x-2);Canvas.SetTop(dot,y-2);canvas.Children.Add(dot);}
        }
    }
}
