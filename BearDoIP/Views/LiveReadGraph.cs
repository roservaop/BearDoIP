using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using BearDoIP.Modules;
using BearDoIP.Uds;
namespace BearDoIP.Views;
// Plot a single raw data byte from successful ReadDataByIdentifier replies.
public sealed class LiveReadGraph:DockPanel
{
    private readonly Canvas canvas=new(){Height=100,Background=Brushes.Black,ClipToBounds=true};
    private readonly ComboBox step=new(){Width=70};
    private readonly ComboBox offset=new(){Width=65,ItemsSource=Enumerable.Range(0,32).ToArray(),SelectedIndex=0};
    private readonly TextBlock status=new(){Text="RAW 0–255 (nu unitate fizică)"};
    private readonly List<SequenceEvent> events=new();
    public LiveReadGraph()
    {
        var bar=new WrapPanel();bar.Children.Add(new TextBlock{Text="Pas: "});bar.Children.Add(step);bar.Children.Add(new TextBlock{Text="Octet după DID: "});bar.Children.Add(offset);bar.Children.Add(status);
        SetDock(bar,Dock.Top);Children.Add(bar);Children.Add(canvas);
        step.SelectionChanged+=(_,_)=>Draw();offset.SelectionChanged+=(_,_)=>Draw();canvas.SizeChanged+=(_,_)=>Draw();
    }
    public void Reset(int n){events.Clear();step.ItemsSource=Enumerable.Range(1,n).ToArray();step.SelectedIndex=n>0?0:-1;Draw();}
    public void Accept(SequenceEvent e){if(e.Direction!="RX"||e.Status!="OK"||!e.Hex.StartsWith("62 ",StringComparison.Ordinal))return;events.Add(e);if(events.Count>1000)events.RemoveAt(0);if(IsVisible)Draw();}
    private void Draw()
    {
        canvas.Children.Clear();
        if(step.SelectedItem is not int s||offset.SelectedItem is not int o)return;
        var pts=events.Where(e=>e.Step==s).Select(e=>HexUtil.Parse(e.Hex)).Where(b=>b.Length>3+o).Select(b=>(int)b[3+o]).ToArray();
        status.Text=pts.Length==0?"RAW: fără eșantioane":$"RAW: {pts[^1]} · min {pts.Min()} · max {pts.Max()} · n={pts.Length}";
        if(pts.Length==0)return;
        double w=canvas.ActualWidth,h=canvas.ActualHeight;if(w<=0||h<=0)return;
        var line=new Polyline{Stroke=Brushes.LimeGreen,StrokeThickness=2};
        for(int i=0;i<pts.Length;i++)line.Points.Add(new Point(pts.Length==1?w/2:5+(w-10)*i/(pts.Length-1),5+(h-10)*(255-pts[i])/255d));
        canvas.Children.Add(line);
        if(pts.Length==1){var dot=new Ellipse{Width=6,Height=6,Fill=Brushes.LimeGreen};Canvas.SetLeft(dot,line.Points[0].X-3);Canvas.SetTop(dot,line.Points[0].Y-3);canvas.Children.Add(dot);}
    }
}
