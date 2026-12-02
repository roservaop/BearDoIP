using System.Text.Json;
using BearDoIP.Core;
using BearDoIP.Obd;
using BearDoIP.Uds;

namespace BearDoIP.Modules;

public enum LiveSource { Obd01, UdsF4, Oem }

/// <summary>One live value. Reading happens on the bus thread; <see cref="Apply"/> on the UI thread.</summary>
public sealed class LiveParam : ObservableObject
{
    private bool _selected;
    private string _valueText = "—";
    private string _minText = "";
    private string _maxText = "";
    private double? _min, _max;

    public string Name { get; init; } = "";
    public string Unit { get; init; } = "";
    public string SourceText { get; init; } = "";
    public LiveSource Source { get; init; }
    public ObdPid? Obd { get; init; }
    public int Did { get; init; }
    public int Start { get; init; }
    public int Len { get; init; } = 1;
    public bool Signed { get; init; }
    public double Scale { get; init; } = 1;
    public double Offset { get; init; }
    public string Format { get; init; } = "num";

    public bool Selected { get => _selected; set => Set(ref _selected, value); }
    public string ValueText { get => _valueText; private set => Set(ref _valueText, value); }
    public string MinText { get => _minText; private set => Set(ref _minText, value); }
    public string MaxText { get => _maxText; private set => Set(ref _maxText, value); }
    public double? Last { get; private set; }
    public List<double> History { get; } = new();

    public (double? Value, string Text) Read(UdsClient uds)
    {
        switch (Source)
        {
            case LiveSource.Obd01:
            {
                var r = uds.Send(new byte[] { 0x01, (byte)Obd!.Pid }, 1000);
                if (!r.Positive || r.Raw.Length < 2 + Obd.Bytes || r.Raw[1] != Obd.Pid) return (null, Err(r));
                var v = Obd.Decode(r.Raw[2..]);
                return (v, Fmt(v));
            }
            case LiveSource.UdsF4:
            {
                var d = uds.ReadDidData(0xF400 | Obd!.Pid, 1000);
                if (d == null || d.Length < Obd.Bytes) return (null, "—");
                var v = Obd.Decode(d);
                return (v, Fmt(v));
            }
            default:
            {
                var r = uds.ReadDid(Did, 1000);
                if (!r.Positive || r.Raw.Length < 3) return (null, Err(r));
                if (((r.Raw[1] << 8) | r.Raw[2]) != Did || Start < 0) return (null, "DID / offset invalid");
                var data = r.Raw[3..];
                if (Format == "hex") return (null, HexUtil.Of(data, Math.Min(Start, data.Length)));
                if (Format == "ascii") return (null, HexUtil.TextOrHex(data.Skip(Start).ToArray()));
                if (Start + Len > data.Length || Len < 1 || Len > 8) return (null, "lungime greșită");
                long raw = 0;
                for (int i = 0; i < Len; i++) raw = (raw << 8) | data[Start + i];
                if (Signed && Len < 8)
                {
                    long sign = 1L << (Len * 8 - 1);
                    if ((raw & sign) != 0) raw -= 1L << (Len * 8);
                }
                var v = raw * Scale + Offset;
                return (v, Fmt(v));
            }
        }
    }

    private static string Err(UdsResponse r) => r.NoResponse ? "—" : r.Nrc >= 0 ? $"NRC {r.Nrc:X2}" : "?";

    private static string Fmt(double v) => Math.Abs(v) >= 1000 ? v.ToString("0") : v.ToString("0.##");

    public void Apply(double? value, string text)
    {
        ValueText = text;
        Last = value;
        if (value is not double v) return;
        _min = _min is double a ? Math.Min(a, v) : v;
        _max = _max is double b ? Math.Max(b, v) : v;
        MinText = Fmt(_min.Value);
        MaxText = Fmt(_max.Value);
        History.Add(v);
        if (History.Count > 300) History.RemoveAt(0);
    }

    public void ResetStats()
    {
        _min = _max = null;
        MinText = MaxText = "";
        History.Clear();
    }
}

/// <summary>OEM live-data definitions from Documents\BearDoIP\valori\*.json.</summary>
public sealed class LiveDefinitionLibrary
{
    public sealed class ParamDef
    {
        public string Name { get; set; } = "";
        public string Unit { get; set; } = "";
        public string Did { get; set; } = "";
        public int Start { get; set; }
        public int Len { get; set; } = 1;
        public bool Signed { get; set; }
        public double Scale { get; set; } = 1;
        public double Offset { get; set; }
        public string Format { get; set; } = "num";
    }

    public sealed class DefFile
    {
        public string Brand { get; set; } = "*";
        public string Ecu { get; set; } = "*";
        public string VariantPrefix { get; set; } = "";
        [System.Text.Json.Serialization.JsonIgnore] public bool W907 { get; set; }
        public List<ParamDef> Params { get; set; } = new();
    }

    private readonly List<DefFile> _files = new();
    public List<string> LoadErrors { get; } = new();

    public LiveDefinitionLibrary() => Reload();

    public void Reload()
    {
        _files.Clear();
        LoadErrors.Clear();
        foreach (var f in DataFiles.JsonFiles(DataFiles.LiveDefs))
        {
            try
            {
                var df = JsonSerializer.Deserialize<DefFile>(File.ReadAllText(f), DataFiles.Json);
                if (df != null)
                {
                    df.W907 = Path.GetFileName(f).Contains("w907", StringComparison.OrdinalIgnoreCase);
                    if (df.W907 && string.IsNullOrWhiteSpace(df.VariantPrefix))
                        df.VariantPrefix = W907Identity.LegacyPrefix(HexUtil.ParseAddr(df.Ecu));
                    _files.Add(df);
                }
            }
            catch (Exception ex) { LoadErrors.Add($"{Path.GetFileName(f)}: {ex.Message}"); }
        }
    }

    public IEnumerable<LiveParam> For(string brand, int ecu, string vin = "", byte[]? variant = null)
    {
        foreach (var f in _files)
        {
            if (f.Brand != "*" && !f.Brand.Equals(brand, StringComparison.OrdinalIgnoreCase)) continue;
            if (f.Ecu != "*" && HexUtil.ParseAddr(f.Ecu) != ecu) continue;
            if (f.W907 && !W907Identity.IsKnownVin(vin)) continue;
            foreach (var p in f.Params)
            {
                var did = HexUtil.ParseInt(p.Did);
                if (did <= 0 || p.Start < 0 || p.Len < 1 || p.Len > 8) continue;
                if (did != 0xF100 && (f.W907 || !string.IsNullOrWhiteSpace(f.VariantPrefix)) && !W907Identity.Matches(variant, f.VariantPrefix)) continue;
                yield return new LiveParam
                {
                    Name = p.Name, Unit = p.Unit, Source = LiveSource.Oem, Did = did,
                    Start = p.Start, Len = p.Len, Signed = p.Signed, Scale = p.Scale, Offset = p.Offset,
                    Format = (p.Format ?? "num").ToLowerInvariant(),
                    SourceText = $"OEM 22 {did:X4}",
                };
            }
        }
    }
}

public static class LiveCatalog
{
    /// <summary>Which parameters this ECU offers: OBD PIDs (service 01, else UDS F4xx) + OEM definitions.</summary>
    public static List<LiveParam> Discover(UdsClient uds, DiagContext ctx, int ecu)
    {
        uds.Select(ecu);
        var list = new List<LiveParam>();
        var src = LiveSource.Obd01;
        var pids = SupportedObd(uds, false);
        if (pids.Count == 0) { pids = SupportedObd(uds, true); src = LiveSource.UdsF4; }
        foreach (var pid in pids)
        {
            if (!ObdPids.All.TryGetValue(pid, out var p)) continue;
            list.Add(new LiveParam
            {
                Name = p.Name, Unit = p.Unit, Source = src, Obd = p,
                SourceText = src == LiveSource.Obd01 ? $"OBD 01 {pid:X2}" : $"UDS 22 F4{pid:X2}",
            });
        }
        var variant = ctx.Profile.Brand == "Mercedes-Benz" && W907Identity.IsKnownVin(ctx.Vin) ? uds.ReadDidData(0xF100, 1000) : null;
        list.AddRange(ctx.LiveDefs.For(ctx.Profile.Brand, ecu, ctx.Vin, variant)
            .DistinctBy(p => (p.Did, p.Start, p.Len, p.Signed, p.Scale, p.Offset, p.Format)));
        if (W907Identity.IsKnownVin(ctx.Vin) && W907Identity.ConfirmedName(ecu, variant) is string name)
            ctx.Log("Identificare F100: " + name);
        return list;
    }

    private static List<int> SupportedObd(UdsClient uds, bool viaUds)
    {
        var res = new List<int>();
        for (int b = 0; b <= 0xC0; b += 0x20)
        {
            byte[]? bm = null;
            if (!viaUds)
            {
                var r = uds.Send(new byte[] { 0x01, (byte)b }, 800);
                if (r.Positive && r.Raw.Length >= 6 && r.Raw[1] == b) bm = r.Raw[2..6];
            }
            else
            {
                var d = uds.ReadDidData(0xF400 | b, 800);
                if (d != null && d.Length >= 4) bm = d[..4];
            }
            if (bm == null) break;
            var s = ObdPids.ParseSupported(b, bm);
            res.AddRange(s.Where(p => p % 0x20 != 0));
            if (!s.Contains(b + 0x20)) break;
        }
        return res;
    }
}
