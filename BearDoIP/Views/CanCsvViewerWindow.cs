using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using BearDoIP.Modules;

namespace BearDoIP.Views;

/// <summary>Full offline CSV viewer, deliberately independent of the diagnostic session.</summary>
public sealed class CanCsvViewerWindow:Window
{
    private readonly DataGrid grid=new(){AutoGenerateColumns=true,IsReadOnly=true,CanUserAddRows=false,EnableRowVirtualization=true,EnableColumnVirtualization=true};
    private readonly TextBox ids=new(){Width=160,ToolTip="ID-uri hex separate prin virgulă. Gol = toate."};
    private readonly ComboBox width=new(){ItemsSource=new[]{"Toate","11 bit","29 bit"},SelectedIndex=0,Width=90};
    private readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap};
    private readonly Button open=new(){Content="Încarcă CSV CAN complet"},apply=new(){Content="Aplică filtru",IsEnabled=false},reset=new(){Content="Arată toate cadrele",IsEnabled=false};
    private readonly Button prev=new(){Content="Pagina anterioară",IsEnabled=false},next=new(){Content="Pagina următoare",IsEnabled=false},close=new(){Content="Închide / Anulează"};
    private CanCsvData? data;
    private readonly Button overview=new(){Content="Evenimente UDS OE (offline)",IsEnabled=false};
    private List<CanCsvFrame> filtered=new();
    private const int PageSize=5000;
    private int page;
    private CancellationTokenSource? active;
    private bool closeRequested;
    public CanCsvViewerWindow(string initialFile="")
    {
        Title="BEAR V3.4 — Analizator CSV CAN complet (offline)";
        Width=Math.Min(1180,SystemParameters.WorkArea.Width);Height=Math.Min(760,SystemParameters.WorkArea.Height);
        MinWidth=560;MinHeight=350;WindowStyle=WindowStyle.SingleBorderWindow;ResizeMode=ResizeMode.CanResize;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var root=new DockPanel{Margin=new Thickness(10)};
        var footer=new StackPanel();DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
        var actions=new WrapPanel();actions.Children.Add(prev);actions.Children.Add(next);actions.Children.Add(close);
        footer.Children.Add(actions);footer.Children.Add(status);
        var header=new StackPanel();DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);
        header.Children.Add(new TextBlock{Text="Vizualizare integrală a capturii — 11/29 biți, fără conexiune la vehicul. Nu transmite cadre.",TextWrapping=TextWrapping.Wrap});
        var tools=new WrapPanel{Margin=new Thickness(0,8,0,8)};
        tools.Children.Add(open);tools.Children.Add(new TextBlock{Text="ID CAN: ",VerticalAlignment=VerticalAlignment.Center});tools.Children.Add(ids);tools.Children.Add(width);tools.Children.Add(apply);tools.Children.Add(reset);tools.Children.Add(overview);header.Children.Add(tools);
        root.Children.Add(grid);Content=root;
        open.Click+=async(_,_)=>{var f=new OpenFileDialog{Filter="CSV CAN BEAR (*.csv)|*.csv"};if(f.ShowDialog(this)==true)await Load(f.FileName);};
        overview.Click+=(_,_)=>{
            if(data!=null)new OeEventWindow(data){Owner=this}.ShowDialog();
        };
        apply.Click+=(_,_)=>Apply();
        reset.Click+=(_,_)=>{ids.Text="";width.SelectedIndex=0;Apply();};
        prev.Click+=(_,_)=>{if(page>0){page--;ShowPage();}};
        next.Click+=(_,_)=>{if((page+1)*PageSize<filtered.Count){page++;ShowPage();}};
        close.Click+=(_,_)=>Close();
        Closing+=(_,e)=>{if(active!=null){e.Cancel=true;closeRequested=true;active.Cancel();}};
        if(!string.IsNullOrWhiteSpace(initialFile)&&File.Exists(initialFile))Loaded+=async(_,_)=>await Load(initialFile);
    }
    private async Task Load(string path)
    {
        if(active!=null)return;
        using var cts=new CancellationTokenSource();active=cts;
        open.IsEnabled=apply.IsEnabled=reset.IsEnabled=prev.IsEnabled=next.IsEnabled=overview.IsEnabled=false;
        status.Text="Se citește captura offline…";
        try
        {
            data=await Task.Run(()=>CanCsvViewerData.Read(path,cts.Token),cts.Token);
            ids.Text="";width.SelectedIndex=0;Apply();
        }
        catch(OperationCanceledException){status.Text="Citire anulată.";}
        catch(Exception ex){status.Text="Eroare: "+ex.Message;}
        finally
        {
            active=null;open.IsEnabled=true;apply.IsEnabled=reset.IsEnabled=overview.IsEnabled=data!=null;
            prev.IsEnabled=page>0;next.IsEnabled=(page+1)*PageSize<filtered.Count;
            if(closeRequested)Close();
        }
    }
    private void Apply()
    {
        if(data==null)return;
        try{filtered=CanCsvViewerData.Filter(data,ids.Text,width.SelectedIndex==1?11:width.SelectedIndex==2?29:0);page=0;ShowPage();}
        catch(FormatException ex){status.Text=ex.Message;}
    }
    private void ShowPage()
    {
        if(data==null)return;
        var rows=filtered.Skip(page*PageSize).Take(PageSize).ToArray();
        grid.ItemsSource=rows;prev.IsEnabled=page>0;next.IsEnabled=(page+1)*PageSize<filtered.Count;
        status.Text=$"{data.FileName} · total {data.Frames.Count:N0} cadre valide · {data.UniqueIds:N0} ID-uri distincte · {data.InvalidRows:N0} linii invalide · filtrate {filtered.Count:N0} · afișate {(rows.Length==0?0:page*PageSize+1):N0}–{page*PageSize+rows.Length:N0}.";
    }
}
