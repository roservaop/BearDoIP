using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using BearDoIP.Core;
using BearDoIP.Modules;
using BearDoIP.Uds;

namespace BearDoIP.Views;

public partial class MonitorWindow : Window
{
    private sealed class Row
    {
        public string Time { get; init; } = "";
        public string Id { get; init; } = "";
        public string Data { get; init; } = "";
    }

    private readonly DiagContext _ctx;
    private readonly ObservableCollection<Row> _rows = new();
    private readonly DispatcherTimer _tick;
    private CancellationTokenSource? _cts;
    private StreamWriter? _writer;
    private string _filter = "";
    private int _total;
    private int _rateBase;
    private DateTime _rateAt = DateTime.Now;
    private bool _newRows;

    public MonitorWindow(DiagContext ctx)
    {
        InitializeComponent();
        _ctx = ctx;
        LstFrames.ItemsSource = _rows;
        _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _tick.Tick += (_, _) => Tick();
        _tick.Start();
        Closed += (_, _) => { Stop(); _tick.Stop(); };
        BtnSave.IsEnabled = false;
    }

    private void Ui(Action a)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.InvokeAsync(a); return; }
        a();
    }

private void SetStatus(string text, bool warn)
    {
        LblStatus.Text = text;
        LblStatus.Foreground = warn
            ? System.Windows.Media.Brushes.OrangeRed
            : System.Windows.Media.Brushes.SlateGray;
    }

   private void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_cts != null) { Stop(); return; }
        if (_ctx.Session is not { } s) { SetStatus("Neconectat — conectează-te întâi în Expert.", true); return; }

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        BtnStart.Content = "Oprește";
        SetStatus("Ascultă canalul…", false);

        _ = Task.Run(async () =>
        {
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    string? why = null;
                    var n = await s.RunAsync(u =>
                    {
                        var r = u.MonitorRaw(OnFrame, 300, ct);
                        why = u.LastRawError;
                        return r;
                    }, ct);

                    if (n < 0)
                    {
                        var msg = string.IsNullOrWhiteSpace(why) ? "canalul CAN nu s-a putut deschide" : why!;
                        Ui(() => { SetStatus("Eroare: " + msg, true); Stop(); });
                        return;
                    }
                    await Task.Delay(30, ct);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Ui(() => { SetStatus("Eroare: " + ex.Message, true); Stop(); }); }
            finally { _cts?.Dispose(); }
        }, ct);
    }
    private void Stop()
    {
        var cts = _cts;
        _cts = null;
        if (cts != null) { try { cts.Cancel(); } catch { } }
        CloseWriter();
        BtnStart.Content = "Pornește";
        SetStatus("Oprit.", false);
    }

    private void OnFrame(int id, byte[] d)
    {
        Interlocked.Increment(ref _total);
        var idText = id.ToString("X3");
        if (_filter.Length > 0 && !idText.Contains(_filter, StringComparison.OrdinalIgnoreCase)) return;

        var row = new Row
        {
            Time = DateTime.Now.ToString("HH:mm:ss.fff"),
            Id = idText,
            Data = HexUtil.Of(d),
        };

        if (_writer != null)
        {
            try { _writer.WriteLine($"{row.Time};{row.Id};{row.Data}"); } catch { }
        }

        _newRows = true;
        Ui(() => _rows.Add(row));
    }

    private void Tick()
    {
        var now = DateTime.Now;
        var dt = (now - _rateAt).TotalSeconds;
        if (dt >= 0.4)
        {
            var rate = (int)((_total - _rateBase) / dt);
            _rateBase = _total;
            _rateAt = now;
            LblCount.Text = $"{_total} cadre · {rate}/s · în listă {_rows.Count}";
        }
        if (_newRows && ChkAuto.IsChecked == true && _rows.Count > 0)
        {
            _newRows = false;
            LstFrames.ScrollIntoView(_rows[^1]);
        }
        if (_rows.Count > 20000)
            while (_rows.Count > 18000) _rows.RemoveAt(0);
        BtnSave.IsEnabled = _rows.Count > 0;
    }

    private void Record_Click(object sender, RoutedEventArgs e)
    {
        if (_writer != null) { CloseWriter(); SetStatus("Înregistrare oprită.", false); return; }

        Directory.CreateDirectory(DataFiles.Recordings);
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "CSV (*.csv)|*.csv|Text (*.txt)|*.txt",
            InitialDirectory = DataFiles.Recordings,
            FileName = $"can_{DateTime.Now:yyyyMMdd_HHmmss}.csv",
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var fi = new FileInfo(dlg.FileName);
            fi.Directory?.Create();
            _writer = new StreamWriter(dlg.FileName, true) { AutoFlush = true };
            _writer.WriteLine($"# BearDoIP monitor {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            TxtRecPath.Text = "Înregistrare: " + dlg.FileName;
            BtnRec.Content = "Oprește înreg.";
            SetStatus("Înregistrez în " + dlg.FileName, false);
        }
        catch (Exception ex) { SetStatus("Fișier: " + ex.Message, true); }
    }

    private void CloseWriter()
    {
        var w = _writer;
        _writer = null;
        if (w != null) { try { w.Flush(); w.Dispose(); } catch { } }
        BtnRec.Content = "Înregistrează";
        TxtRecPath.Text = "Înregistrare: (oprită)";
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_rows.Count == 0) return;
        Directory.CreateDirectory(DataFiles.Recordings);
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "CSV (*.csv)|*.csv|Text (*.txt)|*.txt",
            InitialDirectory = DataFiles.Recordings,
            FileName = $"can_{DateTime.Now:yyyyMMdd_HHmmss}.csv",
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            using var w = new StreamWriter(dlg.FileName);
            w.WriteLine("# BearDoIP monitor");
            foreach (var r in _rows) w.WriteLine($"{r.Time};{r.Id};{r.Data}");
            SetStatus($"Salvat: {dlg.FileName} ({_rows.Count} cadre)", false);
        }
        catch (Exception ex) { SetStatus("Salvare: " + ex.Message, true); }
    }

    private void Clear_Click(object sender, RoutedEventArgs e) => _rows.Clear();
    public void StartAll()
    {
        if (_cts == null) Start_Click(this, new RoutedEventArgs());
        if (_writer == null) AutoRecord();
    }

    private void AutoRecord()
    {
        try
        {
            Directory.CreateDirectory(DataFiles.Recordings);
            var path = Path.Combine(DataFiles.Recordings, $"sess_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
            _writer = new StreamWriter(path, true) { AutoFlush = true };
            _writer.WriteLine($"# BearDoIP sesiune {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            TxtRecPath.Text = "Înregistrare: " + path;
            BtnRec.Content = "Oprește înreg.";
            SetStatus("Înregistrez în " + path, false);
        }
        catch (Exception ex) { SetStatus("Fișier: " + ex.Message, true); }
    } 
    private void Filter_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        var t = TxtFilter.Text.Trim();
        if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) t = t[2..];
        _filter = t;
    }
}
