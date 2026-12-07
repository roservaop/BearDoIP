using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using BearDoIP.Modules;

namespace BearDoIP.Views;

public sealed class UdsCsvImportWindow:Window
{
    private readonly TextBox address=new(){Text="600/580",Width=130};
    private readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,8)};
    private readonly DataGrid grid=new(){AutoGenerateColumns=true,IsReadOnly=true,CanUserAddRows=false,SelectionMode=DataGridSelectionMode.Extended};
    private readonly Button load=new(){Content="Alege CSV și analizează"},add=new(){Content="Adaugă rândurile selectate",IsEnabled=false},all=new(){Content="Selectează primele 200",IsEnabled=false};
    private CancellationTokenSource? active;
    public List<UdsSequenceStep> SelectedRows{get;}=new();
    public UdsCsvImportWindow()
    {
        Title="BEAR V3.1 — Import CSV / ISO-TP (offline)";Width=1150;Height=690;MinWidth=650;MinHeight=400;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var root=new DockPanel{Margin=new Thickness(14)};
        var head=new StackPanel();DockPanel.SetDock(head,Dock.Top);root.Children.Add(head);
        head.Children.Add(new TextBlock{Text="Alege perechea fizică TX/RX, de exemplu 600/580 sau 7E0/7E8. Numai citirile cu răspuns pozitiv corelat pot fi transferate. Comenzile nepermise și răspunsurile incomplete sunt contabilizate, nu transformate în secvențe.",TextWrapping=TextWrapping.Wrap});
        var bar=new WrapPanel{Margin=new Thickness(0,10,0,4)};
        bar.Children.Add(new TextBlock{Text="TX/RX: ",VerticalAlignment=VerticalAlignment.Center});bar.Children.Add(address);bar.Children.Add(load);bar.Children.Add(all);bar.Children.Add(add);head.Children.Add(bar);head.Children.Add(status);
        root.Children.Add(grid);Content=root;
        load.Click+=Load;all.Click+=(_,_)=>{grid.UnselectAll();foreach(var x in grid.Items.Cast<ImportedRead>().Take(200))grid.SelectedItems.Add(x);};
        grid.SelectionChanged+=(_,_)=>add.IsEnabled=active==null&&grid.SelectedItems.Count>0&&grid.SelectedItems.Count<=200;
        add.Click+=(_,_)=>{
            if(active!=null)return;
            var selected=grid.SelectedItems.Cast<ImportedRead>().OrderBy(x=>x.TimeMs).ToArray();
            if(selected.Length is <1 or >200)return;
            try{var rows=selected.Select(x=>x.ToStep()).ToArray();UdsSequenceEngine.Validate(rows,false);SelectedRows.AddRange(rows);DialogResult=true;}
            catch(Exception ex){status.Text=ex.Message;}
        };
        Closing+=(_,e)=>{if(active!=null){active.Cancel();e.Cancel=true;status.Text="Anulare import…";}};
    }
    private async void Load(object sender,RoutedEventArgs e)
    {
        if(active!=null)return;
        var f=new OpenFileDialog{Filter="CSV BEAR (*.csv)|*.csv"};
        if(f.ShowDialog(this)!=true)return;
        using var cts=new CancellationTokenSource();active=cts;
        string pair=address.Text;address.IsEnabled=load.IsEnabled=all.IsEnabled=add.IsEnabled=false;grid.ItemsSource=null;
        status.Text="Analiză offline; fără conexiune la vehicul…";
        try
        {
            var r=await Task.Run(()=>UdsCsvImport.Read(f.FileName,pair,cts.Token),cts.Token);
            grid.ItemsSource=r.Reads;
            status.Text=$"{r.Format} · linii {r.Lines:N0} · cadre/evenimente filtrate {r.Filtered:N0} · citiri confirmate {r.Completed:N0} · excluse {r.Excluded:N0} · fără pereche validă {r.Unmatched:N0} · invalide {r.Invalid:N0}"+(r.Truncated?" · limită import atinsă":"")+" · selectează maximum 200 rânduri.";
            all.IsEnabled=r.Reads.Count>0;
        }
        catch(OperationCanceledException){status.Text="Import anulat.";}
        catch(Exception ex){status.Text="Eroare import: "+ex.Message;}
        finally{active=null;address.IsEnabled=load.IsEnabled=true;add.IsEnabled=grid.SelectedItems.Count is >0 and <=200;}
    }
}
