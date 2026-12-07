using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.Win32;
using BearDoIP.Core;
using BearDoIP.Modules;

namespace BearDoIP.Views;

public sealed class UdsSequenceWindow : Window
{
    private readonly DiagContext ctx;
    private readonly ObservableCollection<UdsSequenceStep> rows=new();
    private readonly ObservableCollection<SequenceEvent> events=new();
    private readonly DataGrid editor=new(){AutoGenerateColumns=false,CanUserAddRows=false,SelectionMode=DataGridSelectionMode.Single};
    private readonly DataGrid live=new(){AutoGenerateColumns=true,IsReadOnly=true,CanUserAddRows=false};
    private readonly ComboBox cycles=new(){ItemsSource=new[]{1,2,5,10,20},SelectedIndex=0,Width=75};
    private readonly CheckBox stopOnError=new(){Content="Oprire la prima eroare",IsChecked=true};
    private readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap};
    private readonly TextBlock packetCount=new(){Text="0 / 200 cereri în pachet",FontWeight=FontWeights.Bold};
    private readonly Button start=new(){Content="TRIMITE PACHET (citire)",MinHeight=36,MinWidth=185,FontWeight=FontWeights.Bold}, stop=new(){Content="STOP",IsEnabled=false};
    private readonly WrapPanel tools=new();
    private CancellationTokenSource? cancel;
    private bool closeRequested;
    private readonly LiveReadGraph graph=new();
    public UdsSequenceWindow(DiagContext context)
    {
        ctx=context;Title="BEAR V3.4 — Editor secvențe UDS + LIVE";Width=Math.Min(1150,SystemParameters.WorkArea.Width);Height=Math.Min(780,SystemParameters.WorkArea.Height);MinWidth=600;MinHeight=390;WindowStyle=WindowStyle.SingleBorderWindow;ResizeMode=ResizeMode.CanResize;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Background=new SolidColorBrush(Color.FromRgb(19,38,61));Foreground=Brushes.White;
        var root=new DockPanel{Margin=new Thickness(10)};
        var footer=new StackPanel();DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
        var head=new StackPanel();DockPanel.SetDock(head,Dock.Top);root.Children.Add(head);
        head.Children.Add(new TextBlock{Text="Editor secvențe UDS",FontSize=24,FontWeight=FontWeights.SemiBold});
        head.Children.Add(new TextBlock{Text="NUMAI CITIRE · TX/RX fizic 11-bit, adresă ECU 29-bit. Pauza se aplică după răspuns. LIVE = date UDS brute, nu captură CAN completă.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,8)});
        void ButtonAdd(string label,Action action){var b=new Button{Content=label,Margin=new Thickness(0,0,6,4)};b.Click+=(_,_)=>{try{action();}catch(Exception ex){status.Text=ex.Message;}};tools.Children.Add(b);}
        ButtonAdd("+ Mesaj",()=>{if(rows.Count>=200)throw new FormatException("Pachet plin.");rows.Add(new());});
        ButtonAdd("Golește pachet",()=>{if(MessageBox.Show(this,"Golești pachetul curent?","Confirmare",MessageBoxButton.YesNo)==MessageBoxResult.Yes)rows.Clear();});
        ButtonAdd("Duplică",()=>{if(editor.SelectedItem is UdsSequenceStep x)rows.Insert(rows.IndexOf(x)+1,x.Copy());});
        ButtonAdd("Șterge",()=>{if(editor.SelectedItem is UdsSequenceStep x)rows.Remove(x);});
        ButtonAdd("↑",()=>Move(-1));ButtonAdd("↓",()=>Move(1));
        ButtonAdd("Vizualizează CSV complet",()=>new CanCsvViewerWindow{Owner=this}.ShowDialog());ButtonAdd("Import CSV (citiri)",ImportCsv);ButtonAdd("Încarcă TXT",Load);ButtonAdd("Salvează TXT",Save);
        ButtonAdd("Exemplu W177",()=>{rows.Clear();rows.Add(new(){Address="600/580",Label="DMFL177 F100"});rows.Add(new(){Address="7E0/7E8",Label="Motor F100"});rows.Add(new(){Address="7E0/7E8",Request="22 F1 90",Label="VIN"});});
        head.Children.Add(new ScrollViewer{Content=tools,MaxHeight=90,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        void Col(string title,string field,int width)=>editor.Columns.Add(new DataGridTextColumn{Header=title,Binding=new Binding(field){UpdateSourceTrigger=UpdateSourceTrigger.LostFocus,ValidatesOnExceptions=true},Width=width});
        Col("TX/RX sau ECU","Address",125);Col("UDS HEX","Request",180);Col("Delay ms","DelayMs",85);Col("Timeout ms","TimeoutMs",95);Col("Prefix RX","Expected",140);Col("Etichetă","Label",180);Col("RX original","OriginalResponse",220);
        editor.ItemsSource=rows;
        var bar=new WrapPanel{Margin=new Thickness(0,10,0,6)};bar.Children.Add(new TextBlock{Text="Repetări: ",VerticalAlignment=VerticalAlignment.Center});bar.Children.Add(cycles);bar.Children.Add(stopOnError);bar.Children.Add(start);bar.Children.Add(stop);var close=new Button{Content="Închide",MinHeight=36};close.Click+=(_,_)=>Close();bar.Children.Add(close);footer.Children.Add(bar);
        footer.Children.Add(packetCount);footer.Children.Add(new ScrollViewer{Content=status,MaxHeight=58,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var body=new Grid();
        body.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        body.RowDefinitions.Add(new RowDefinition{Height=new GridLength(6)});
        body.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        var upper=new DockPanel();var label=new TextBlock{Text="1. Pachet pregătit"};DockPanel.SetDock(label,Dock.Top);upper.Children.Add(label);upper.Children.Add(editor);body.Children.Add(upper);
        var split=new GridSplitter{Height=6,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch,ResizeDirection=GridResizeDirection.Rows};Grid.SetRow(split,1);body.Children.Add(split);
        var lower=new DockPanel();var liveLabel=new TextBlock{Text="2. LIVE TX/RX — comparație răspuns"};DockPanel.SetDock(liveLabel,Dock.Top);lower.Children.Add(liveLabel);
        var graphToggle=new CheckBox{Content="Grafic LIVE (octet de date brut)",Margin=new Thickness(0,3,0,3)};
        DockPanel.SetDock(graphToggle,Dock.Top);lower.Children.Add(graphToggle);
        graph.Visibility=Visibility.Collapsed;DockPanel.SetDock(graph,Dock.Bottom);lower.Children.Add(graph);
        graphToggle.Checked+=(_,_)=>graph.Visibility=Visibility.Visible;graphToggle.Unchecked+=(_,_)=>graph.Visibility=Visibility.Collapsed;
        live.ItemsSource=events;lower.Children.Add(live);Grid.SetRow(lower,2);body.Children.Add(lower);root.Children.Add(body);Content=root;
        rows.CollectionChanged+=(_,_)=>packetCount.Text=$"{rows.Count} / 200 cereri în pachet";start.Click+=Run;stop.Click+=(_,_)=>cancel?.Cancel();
        Closing+=(_,e)=>{if(cancel!=null){e.Cancel=true;closeRequested=true;cancel.Cancel();}};
    }
    private void Commit()
    {
        if(!editor.CommitEdit(DataGridEditingUnit.Cell,true)||!editor.CommitEdit(DataGridEditingUnit.Row,true))
            throw new FormatException("Corectează valoarea din celula marcată.");
    }
    private void Move(int d){Commit();if(editor.SelectedItem is UdsSequenceStep x){int i=rows.IndexOf(x),j=i+d;if(j>=0&&j<rows.Count){rows.Move(i,j);editor.SelectedItem=x;}}}
    private bool Is29=>ctx.Session?.Is29??ctx.Profile.Is29;
    private void ImportCsv()
    {
        Commit();
        if(Is29){status.Text="Importul CSV V3.1 este limitat la perechi CAN 11-bit.";return;}
        if(rows.Count>=200){status.Text="Pachet plin. Salvează și golește înaintea altui import.";return;}
        var dialog=new UdsCsvImportWindow(ctx,200-rows.Count){Owner=this};
        if(dialog.ShowDialog()!=true)return;
        var combined=rows.Select(x=>x.Copy()).Concat(dialog.SelectedRows).ToArray();

        UdsSequenceEngine.Validate(combined,false);
        rows.Clear();foreach(var r in combined)rows.Add(r);
        status.Text=$"Import finalizat: {dialog.SelectedRows.Count} cereri adăugate, total {rows.Count}. Verifică pachetul și apasă TRIMITE PACHET (citire). Nimic nu a fost transmis.";
    }
    private void Load()
    {
        var f=new OpenFileDialog{Filter="Pachet UDS (*.txt)|*.txt"};
        if(f.ShowDialog(this)!=true)return;
        if(new FileInfo(f.FileName).Length>400000)throw new FormatException("Fișier prea mare.");
        var imported=UdsSequenceEngine.Parse(File.ReadAllText(f.FileName));
        UdsSequenceEngine.Validate(imported,Is29);
        rows.Clear();foreach(var r in imported)rows.Add(r);status.Text="Pachet validat și încărcat. Nu s-a transmis nimic.";
    }
    private void Save()
    {
        Commit();UdsSequenceEngine.Validate(rows,Is29);
        var f=new SaveFileDialog{Filter="Pachet UDS (*.txt)|*.txt",FileName="secventa_uds.txt"};
        if(f.ShowDialog(this)==true){File.WriteAllText(f.FileName,UdsSequenceEngine.Serialize(rows));status.Text="Pachet salvat: "+f.FileName;}
    }
    private async void Run(object sender,RoutedEventArgs args)
    {
        if(cancel!=null)return;
        if(ctx.Session is not { } session||session.Kind!=TransportKind.J2534){status.Text="Conectează KTS/J2534. DoIP și CDC nu sunt activate în acest editor TEST.";return;}
        UdsSequenceStep[] snapshot;
        int count=(int)cycles.SelectedItem;bool halt=stopOnError.IsChecked==true;
        try{Commit();snapshot=rows.Select(x=>x.Copy()).ToArray();UdsSequenceEngine.Validate(snapshot,session.Is29);if(snapshot.Length*count>1000)throw new FormatException("Maximum 1000 cereri.");}
        catch(Exception ex){status.Text=ex.Message;return;}
        if(MessageBox.Show(this,$"Trimit {snapshot.Length*count} cereri de citire. Vehicul staționar, alimentare stabilă, ceilalți testeri activi deconectați?", "Confirmare",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        if(ctx.Session!=session)return;
        using var cts=new CancellationTokenSource();cancel=cts;editor.IsEnabled=tools.IsEnabled=cycles.IsEnabled=stopOnError.IsEnabled=start.IsEnabled=false;stop.IsEnabled=true;events.Clear();graph.Reset(snapshot.Length);
        string file="";
        try
        {
            Directory.CreateDirectory(DataFiles.Recordings);
            file=System.IO.Path.Combine(DataFiles.Recordings,"uds_sequence_"+DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff")+"_"+Guid.NewGuid().ToString("N")[..8]+".csv");
            using var writer=new StreamWriter(new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.Read),new System.Text.UTF8Encoding(true)){AutoFlush=true};
            writer.WriteLine("utc,cycle,step,direction,address,hex,status,elapsed_ms,label,original_rx,comparison");
            File.WriteAllText(System.IO.Path.ChangeExtension(file,"txt"),UdsSequenceEngine.Serialize(snapshot));
            status.Text="Rulare cu acces exclusiv la adaptor…";
            var result=await session.RunAsync(u=>UdsSequenceEngine.Run(u,snapshot,session.Is29,count,halt,e=>{
                writer.WriteLine(UdsSequenceEngine.Csv(e));
                Dispatcher.Invoke(()=>{events.Add(e);live.ScrollIntoView(e);graph.Accept(e);});
            },cts.Token),cts.Token);
            status.Text=$"{(result.Cancelled?"Oprit":result.Failed>0?"Încheiat cu erori":"Finalizat")} · OK {result.Passed}, erori {result.Failed} · {file}";
        }
        catch(OperationCanceledException){status.Text="Oprit înaintea începerii. "+file;}
        catch(Exception ex){status.Text="Eroare: "+ex.Message+" · "+file;}
        finally{cancel=null;editor.IsEnabled=tools.IsEnabled=cycles.IsEnabled=stopOnError.IsEnabled=start.IsEnabled=true;stop.IsEnabled=false;if(closeRequested)Close();}
    }
}
