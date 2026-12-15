using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using BearDoIP.Core;
using BearDoIP.Modules;

namespace BearDoIP.Views;

public partial class ClassIdentWindow : Window
{
    private readonly DiagContext _ctx;
    private readonly List<IdentRow> _rows = new();
    private readonly List<DtcRow> _dtcs = new();
    private readonly List<int> _seen = new();
    private CancellationTokenSource? _cts;
    private int _ok, _bad;

    public ClassIdentWindow(DiagContext ctx)
    {
        InitializeComponent();
        _ctx = ctx;
        Closed += (_, _) => Stop();
    }

    private void Append(string s)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.InvokeAsync(() => Append(s)); return; }
        if (TxtLog.Text.Length > 200_000) TxtLog.Text = TxtLog.Text[^100_000..];
        TxtLog.AppendText($"{DateTime.Now:HH:mm:ss.fff}  {s}\n");
        TxtLog.ScrollToEnd();
    }

    private void AddRow(IdentRow r)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.InvokeAsync(() => AddRow(r)); return; }
        _rows.Add(r);
    }

    private void AddDtc(DtcRow r)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.InvokeAsync(() => AddDtc(r)); return; }
        _dtcs.Add(r);
    }

    private static string FieldName(string request) => request switch
    {
        "01 00" => "Informatie diagnostică activă",
        "01 01" => "Informatie diagnostică activă 2",
        "01 03" => "Contor de stare",
        "09 00" => "Furnizor",
        "09 0B" => "Identificare ECU",
        "09 04" => "Număr de piesă",
        "09 02" => "VIN",
        "09 06" => "Fingerprint VSM",
        _ => request,
    };

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
        if (_cts != null) return;
        if (_ctx.Session is not { } s) { Append("Neconectat — conectează-te în fereastra principală."); return; }
        if (s.Kind != TransportKind.J2534) { Append("Testul cere transport J2534 (CAN). DoIP nu duce cadre brute."); return; }
        if (!_ctx.Profile.Is29) Append("Atenție: profilul nu e pe 29 biți, cadrele 18DB33F1 vor fi refuzate.");

        _rows.Clear(); _dtcs.Clear(); _seen.Clear(); TxtRows.Clear(); _ok = _bad = 0;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        BtnRun.IsEnabled = false; BtnDtc.IsEnabled = false; BtnStop.IsEnabled = true; BtnExport.IsEnabled = false;
        LblStatus.Foreground = System.Windows.Media.Brushes.Gray;
        LblStatus.Text = "Rulez blocul de identificare…";

        try
        {
            Directory.CreateDirectory(DataFiles.Recordings);
            var runner = new ClassIdentRunner(s, Append, AddRow);
            await runner.RunAsync(ct);

            _seen.AddRange(runner.Seen);
            foreach (var ecu in runner.Seen)
                foreach (var (sid, did, label) in IdentDecode.Jobs)
                    if (!_rows.Any(r => r.Ecu == ecu && r.Request == $"{sid:X2} {did:X2}"))
                        AddRow(new IdentRow { Ecu = ecu, Label = label, Request = $"{sid:X2} {did:X2}", Verdict = IdentVerdict.NoAnswer });

            Judge(runner.Seen.Count);
        }
        catch (OperationCanceledException) { Append("Oprit de utilizator."); LblStatus.Text = "Oprit"; }
        catch (Exception ex) { Append("Eroare: " + ex.Message); LblStatus.Text = "Eroare"; }
        finally
        {
            TxtRows.Text = BuildReport();
            BtnExport.IsEnabled = _rows.Count > 0;
            BtnDtc.IsEnabled = _seen.Count > 0;
            if (_rows.Count > 0) SaveReport();
            _cts?.Dispose(); _cts = null;
            BtnRun.IsEnabled = true; BtnStop.IsEnabled = false;
        }
    }

    private async void Dtc_Click(object sender, RoutedEventArgs e)
    {
        if (_cts != null) return;
        if (_ctx.Session is not { } s || _seen.Count == 0) { Append("Rulează întâi testul de identificare."); return; }

        _dtcs.Clear();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        BtnDtc.IsEnabled = false; BtnRun.IsEnabled = false; BtnStop.IsEnabled = true;
        LblStatus.Foreground = System.Windows.Media.Brushes.Gray;
        LblStatus.Text = "Citesc defectele…";

        try { await ClassDtcReader.RunAsync(s, _seen, Append, AddDtc, ct); }
        catch (OperationCanceledException) { Append("Oprit."); }
        catch (Exception ex) { Append("DTC: " + ex.Message); }
        finally
        {
            LblStatus.Text = $"Citire terminată — {_dtcs.Count} defecte pe {_seen.Count} ECU";
            LblStatus.Foreground = _dtcs.Count == 0 ? System.Windows.Media.Brushes.MediumSeaGreen : System.Windows.Media.Brushes.Orange;
            TxtRows.Text = BuildReport();
            SaveReport();
            _cts?.Dispose(); _cts = null;
            BtnDtc.IsEnabled = true; BtnRun.IsEnabled = true; BtnStop.IsEnabled = false;
        }
    }

    private void Judge(int ecus)
    {
        Append($"Vehicul: {TxtVin.Text.Trim()} · profil {_ctx.Profile.Name} · ECU care au răspuns: " +
               (ecus == 0 ? "niciunul" : string.Join(", ", _rows.Select(r => $"0x{r.Ecu:X2}").Distinct())));

        var expected = TxtVin.Text.Trim().ToUpperInvariant();
        var vin = _rows.FirstOrDefault(r => r.Request == "09 02" && r.Verdict == IdentVerdict.Ok);
        var fps = _rows.Where(r => r.Request == "09 06" && r.Verdict == IdentVerdict.Ok).ToList();
        _ok = _rows.Count(r => r.Verdict == IdentVerdict.Ok);
        _bad = _rows.Count(r => r.Verdict is IdentVerdict.Malformed or IdentVerdict.Nrc);

        var msg = new List<string>();
        if (ecus == 0) msg.Add("niciun ECU nu a răspuns la broadcast");
        if (vin == null) msg.Add("VIN nu a putut fi citit");
        else if (expected.Length == 17 && vin.Value != expected) msg.Add($"VIN diferit: {vin.Value}, așteptat {expected}");
        if (fps.Count == 0) msg.Add("niciun fingerprint — ECU-urile par fără VSM");

        var repeat = CheckFingerprints(fps);
        if (repeat.Count > 0) msg.Add("fingerprint repetat față de sesiunea anterioară: " + string.Join(", ", repeat));

        var pass = ecus > 0 && vin != null && (expected.Length != 17 || vin.Value == expected) && _bad == 0;
        LblStatus.Text = pass ? $"TRECUT — {ecus} ECU, {_ok} valori valide" : "EȘEC — " + string.Join("; ", msg);
        LblStatus.Foreground = pass ? System.Windows.Media.Brushes.MediumSeaGreen : System.Windows.Media.Brushes.OrangeRed;
        Append(LblStatus.Text);
        _ctx.Log("E-Class: " + LblStatus.Text);
    }

    private string BuildReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine("BearDoIP — RAPORT IDENTIFICARE SI DEFECTE E-CLASS");
        sb.AppendLine($"Data: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"VIN așteptat: {TxtVin.Text.Trim()}   Profil: {_ctx.Profile.Name}");
        sb.AppendLine(new string('-', 78));

        if (_rows.Count == 0) sb.AppendLine("(niciun răspuns înregistrat)");

        foreach (var grp in _rows.GroupBy(r => r.Ecu).OrderBy(g => g.Key))
        {
            var ok = grp.Count(r => r.Verdict == IdentVerdict.Ok);
            sb.AppendLine();
            sb.AppendLine($"ECU 0x{grp.Key:X2} — {ok}/{grp.Count()} valori valide");
            foreach (var r in grp.OrderBy(r => r.Request))
            {
                var v = r.Verdict == IdentVerdict.Ok
                    ? r.Value
                    : r.VerdictText + (r.Detail.Length > 0 ? " (" + r.Detail + ")" : "");
                sb.AppendLine($"  {FieldName(r.Request),-32}: {v}");
            }

            var dtcs = _dtcs.Where(d => d.Ecu == grp.Key).ToList();
            sb.AppendLine($"  {"DEFECTE",-32}: {dtcs.Count}");
            foreach (var d in dtcs) sb.AppendLine($"    {d.Code,-12} [{d.Text}]");
        }

        sb.AppendLine();
        sb.AppendLine("VERDICT: " + LblStatus.Text);
        return sb.ToString();
    }

    private void SaveReport()
    {
        try
        {
            Directory.CreateDirectory(DataFiles.Recordings);
            var path = Path.Combine(DataFiles.Recordings, $"raport_eclass_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
            File.WriteAllText(path, BuildReport());
            Append("Raport: " + path);
        }
        catch (Exception ex) { Append("Raport: " + ex.Message); }
    }

    private List<string> CheckFingerprints(List<IdentRow> fps)
    {
        var path = Path.Combine(DataFiles.Recordings, "classident_fp.txt");
        var old = new Dictionary<int, string>();
        try
        {
            if (File.Exists(path))
                foreach (var l in File.ReadAllLines(path))
                {
                    var p = l.Split(';');
                    if (p.Length >= 2 && int.TryParse(p[0], out var a)) old[a] = p[1];
                }
        }
        catch { }

        var repeated = new List<string>();
        foreach (var r in fps)
            if (old.TryGetValue(r.Ecu, out var prev) && prev == r.Value) repeated.Add($"0x{r.Ecu:X2}");

        try
        {
            using var w = new StreamWriter(path);
            foreach (var r in fps) w.WriteLine($"{r.Ecu};{r.Value};{DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        }
        catch { }
        return repeated;
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => Stop();

    private void Stop()
    {
        var cts = _cts;
        if (cts != null) { try { cts.Cancel(); } catch { } }
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        TxtLog.Clear(); TxtRows.Clear(); _rows.Clear(); _dtcs.Clear(); _seen.Clear();
        BtnDtc.IsEnabled = false; BtnExport.IsEnabled = false;
    }

    private void Export_Click(object sender, RoutedEventArgs e) => SaveReport();
}
