using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using BearDoIP.Modules;
using BearDoIP.Core;
using BearDoIP.Uds;

namespace BearDoIP.Views;

public sealed class UdsCsvImportWindow:Window
{
    private readonly DiagContext ctx;
    private readonly int capacity;
    private readonly Button addAll=new(){Content="Adaugă toate citirile afișate",MinHeight=36,FontWeight=FontWeights.Bold,IsEnabled=false};
    private readonly TextBox address=new(){Text="600/580",Width=110};
    private readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,8)};
    private readonly DataGrid grid=new(){AutoGenerateColumns=true,IsReadOnly=true,CanUserAddRows=false,SelectionMode=DataGridSelectionMode.Extended};
    private readonly ListBox ecus=new(){SelectionMode=SelectionMode.Extended,Height=125,DisplayMemberPath="Display"};
    private readonly ComboBox profile=new(){ItemsSource=new[]{"Auto (VIN din CSV)","W177 A180","W907 Sprinter","W213 / Mercedes generic","W211 / W219","W203 / W209","Altele / generic"},SelectedIndex=0,Width=200};
    private readonly Button load=new(){Content="Detectează ECU din CSV"},manual=new(){Content="Import manual TX/RX"},add=new(){Content="Adaugă doar selecția",MinHeight=36,FontWeight=FontWeights.Bold,IsEnabled=false},all=new(){Content="Selectează max. 200 citiri",IsEnabled=false};
    private CancellationTokenSource? active;private bool closeRequested;
    private UdsCsvImport.AutoResult? result;private string file="";
    private sealed record EcuOption(string Address,string Display,string Name);
    public List<UdsSequenceStep> SelectedRows{get;}=new();
    public UdsCsvImportWindow(DiagContext context,int remaining=200)
    {
        ctx=context;capacity=Math.Clamp(remaining,1,200);Title="BEAR V3.3 — Import CSV (pasul 1 din 2)";Width=Math.Min(1200,SystemParameters.WorkArea.Width);Height=Math.Min(750,SystemParameters.WorkArea.Height);MinWidth=600;MinHeight=380;WindowStyle=WindowStyle.SingleBorderWindow;ResizeMode=ResizeMode.CanResize;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var root=new DockPanel{Margin=new Thickness(10)};
        var footer=new StackPanel();DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
        var head=new StackPanel();DockPanel.SetDock(head,Dock.Top);root.Children.Add(head);
        head.Children.Add(new TextBlock{Text="Detectare candidată din schimburi de citire corelate. Selectează unul sau mai multe ECU. Profilul ales este referință, nu confirmare a identității vehiculului. Numai citirile validate sunt transferate.",TextWrapping=TextWrapping.Wrap});
        var bar=new WrapPanel{Margin=new Thickness(0,10,0,4)};
        bar.Children.Add(profile);bar.Children.Add(load);bar.Children.Add(new TextBlock{Text="TX/RX: ",VerticalAlignment=VerticalAlignment.Center});bar.Children.Add(address);bar.Children.Add(manual);head.Children.Add(bar);
        head.Children.Add(ecus);
        var actions=new WrapPanel();var preview=new Button{Content="Vezi CSV complet"};preview.Click+=(_,_)=>new CanCsvViewerWindow(file){Owner=this}.ShowDialog();actions.Children.Add(preview);actions.Children.Add(addAll);actions.Children.Add(add);actions.Children.Add(all);var exit=new Button{Content="Închide / Anulează",MinHeight=36};exit.Click+=(_,_)=>Close();actions.Children.Add(exit);footer.Children.Add(actions);
        var selection=new TextBlock{Text="Selectează cererile; importul nu transmite.",TextWrapping=TextWrapping.Wrap};footer.Children.Add(selection);footer.Children.Add(new ScrollViewer{Content=status,MaxHeight=58,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        root.Children.Add(grid);Content=root;
        load.Click+=async(_,_)=>await Load(true);manual.Click+=async(_,_)=>await Load(false);
        profile.SelectionChanged+=(_,_)=>{if(active==null&&result!=null)Populate();};
        ecus.SelectionChanged+=(_,_)=>Filter();
        all.Content=$"Selectează max. {capacity}";
        all.Click+=(_,_)=>{grid.UnselectAll();foreach(var x in grid.Items.Cast<ImportedRead>().Take(capacity))grid.SelectedItems.Add(x);};
        grid.SelectionChanged+=(_,_)=>{add.IsEnabled=active==null&&grid.SelectedItems.Count>0&&grid.SelectedItems.Count<=capacity;selection.Text=$"Selectate {grid.SelectedItems.Count} din {grid.Items.Count} citiri. După adăugare revii la TRIMITE PACHET.";};
        void Transfer(ImportedRead[] selected)
        {
            if(active!=null||selected.Length<1)return;
            if(selected.Length>capacity)
            {
                status.Text=$"Sunt {selected.Length} citiri și {capacity} locuri libere. Selectează un grup de maximum {capacity}; nu se taie automat captura.";
                return;
            }
            try{var prepared=UdsCsvImport.ToChronologicalSteps(selected);UdsSequenceEngine.Validate(prepared,false);SelectedRows.Clear();SelectedRows.AddRange(prepared);DialogResult=true;}
            catch(Exception ex){status.Text=ex.Message;}
        }
        add.Click+=(_,_)=>Transfer(grid.SelectedItems.Cast<ImportedRead>().ToArray());
        addAll.Click+=(_,_)=>Transfer(grid.Items.Cast<ImportedRead>().ToArray());
        Closing+=(_,e)=>{if(active!=null){active.Cancel();e.Cancel=true;closeRequested=true;}};
    }
    private string Name(UdsCsvImport.PairEvidence p)
    {
        int addr=HexUtil.ParseAddr(p.Address);byte[]? id=p.F100.Length==6?Convert.FromHexString(p.F100):null;
        string? name=profile.SelectedIndex switch
        {
            1=>W177Identity.ReferenceName(addr,id),
            2=>W907Identity.ConfirmedName(addr,id)??ctx.EcuNames.Lookup("Mercedes-Benz",addr,W907Identity.IsKnownVin(p.Vin)?p.Vin:""),
            4=>MercedesCanReference.Lookup(VehicleProfile.Mercedes211219.Id,addr),
            5=>MercedesCanReference.Lookup(VehicleProfile.Mercedes203209.Id,addr),
            0=>p.Name.StartsWith("ECU ")?(W907Identity.IsKnownVin(p.Vin)?ctx.EcuNames.Lookup("Mercedes-Benz",addr,p.Vin):null):p.Name,
            _=>null
        };
        return name==null?"ECU "+p.Address:name+(profile.SelectedIndex==0?"":" (referință profil)");
    }
    private void Populate()
    {
        if(result==null)return;
        ecus.ItemsSource=result.Pairs.Select(p=>new EcuOption(p.Address,$"{p.Address} · {Name(p)} · F100 {p.F100} · {p.Count} citiri",Name(p))).ToList();
        ecus.SelectAll();Filter();
    }
    private void Filter()
    {
        if(result==null)return;
        var selected=ecus.SelectedItems.Cast<EcuOption>().ToDictionary(x=>x.Address,x=>x.Name);
        var list=result.Reads.Where(x=>selected.ContainsKey(x.Address)).Select(x=>x with{Ecu=selected[x.Address]}).OrderBy(x=>x.SourceTimeUs).ToList();
        grid.ItemsSource=list;all.IsEnabled=active==null&&list.Count>0;addAll.IsEnabled=active==null&&list.Count>0;
        status.Text=$"{result.Lines:N0} linii · {result.Pairs.Count} perechi candidate · {list.Count:N0} citiri afișate · {result.Ambiguous} ambiguități · {result.Invalid} linii invalide"+(result.Truncated?" · limită import atinsă":"")+$" · {capacity} locuri libere. Adaugă toate dacă încap sau selectează un grup.";
    }
    private async Task Load(bool automatic)
    {
        if(active!=null)return;
        var f=new OpenFileDialog{Filter="CSV BEAR (*.csv)|*.csv",FileName=file};
        if(f.ShowDialog(this)!=true)return;
        file=f.FileName;
        using var cts=new CancellationTokenSource();active=cts;
        string pair=address.Text;address.IsEnabled=load.IsEnabled=manual.IsEnabled=profile.IsEnabled=ecus.IsEnabled=all.IsEnabled=add.IsEnabled=addAll.IsEnabled=false;result=null;ecus.ItemsSource=null;grid.ItemsSource=null;
        status.Text="Analiză offline; fără transmisie…";
        try
        {
            if(automatic)result=await Task.Run(()=>UdsCsvImport.Discover(file,cts.Token),cts.Token);
            else
            {
                var r=await Task.Run(()=>UdsCsvImport.Read(file,pair,cts.Token),cts.Token);
                var p=r.Reads.FirstOrDefault();
                var id=r.Reads.Where(x=>x.Request=="22 F1 00").Select(x=>HexUtil.Parse(x.Response)).FirstOrDefault(x=>x.Length>=6);
                result=new UdsCsvImport.AutoResult(p==null?new():new(){new(p.Address,r.Reads.Count,id==null?"":Convert.ToHexString(id.AsSpan(3,3)),"","ECU "+p.Address)},r.Reads,r.Lines,0,r.Invalid,r.Truncated);
            }
            Populate();
        }
        catch(OperationCanceledException){status.Text="Import anulat.";}
        catch(Exception ex){status.Text="Eroare import: "+ex.Message;}
        finally{active=null;address.IsEnabled=load.IsEnabled=manual.IsEnabled=profile.IsEnabled=ecus.IsEnabled=true;all.IsEnabled=addAll.IsEnabled=grid.Items.Count>0;add.IsEnabled=grid.SelectedItems.Count>0&&grid.SelectedItems.Count<=capacity;if(closeRequested)Close();}
    }
}
