using System.Windows;
using System.Windows.Controls;
using BearDoIP.Modules;
namespace BearDoIP.Views;
public sealed class OeEventWindow:Window
{
    public OeEventWindow(CanCsvData data)
    {
        Title="BEAR V3.4 — Evenimente OE (offline)";Width=Math.Min(850,SystemParameters.WorkArea.Width);Height=Math.Min(650,SystemParameters.WorkArea.Height);WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var root=new DockPanel{Margin=new Thickness(10)};
        var header=new StackPanel();DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);
        header.Children.Add(new TextBlock{Text="Evenimente UDS single-frame observate. Nu confirmă funcția mecanică și nu reconstruiește multi-frame aici.",TextWrapping=TextWrapping.Wrap});
        var bar=new WrapPanel();var tx=new TextBox{Text="",Width=95};var rx=new TextBox{Text="",Width=95};
        var scan=new Button{Content="Analizează pereche"};var close=new Button{Content="Închide"};var status=new TextBlock{TextWrapping=TextWrapping.Wrap};
        bar.Children.Add(new TextBlock{Text="TX "});bar.Children.Add(tx);bar.Children.Add(new TextBlock{Text=" RX "});bar.Children.Add(rx);bar.Children.Add(scan);bar.Children.Add(close);header.Children.Add(bar);header.Children.Add(status);
        var grid=new DataGrid{AutoGenerateColumns=true,IsReadOnly=true,CanUserAddRows=false,EnableRowVirtualization=true};root.Children.Add(grid);Content=root;
        close.Click+=(_,_)=>Close();
        scan.Click+=async(_,_)=>{
            if(!scan.IsEnabled)return;
            string a=tx.Text,b=rx.Text;if(string.IsNullOrWhiteSpace(a)||string.IsNullOrWhiteSpace(b)){status.Text="Completează TX și RX.";return;}
            scan.IsEnabled=false;
            try{var rows=await Task.Run(()=>OeEventSummary.Read(data,a,b));grid.ItemsSource=rows;status.Text=$"{rows.Count} evenimente observate. Fără transmisie.";}
            catch(Exception e){status.Text=e.Message;}
            finally{scan.IsEnabled=true;}
        };
    }
}
