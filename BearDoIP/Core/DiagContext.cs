using System.Collections.ObjectModel;
using BearDoIP.Modules;
using BearDoIP.Transport;

namespace BearDoIP.Core;

/// <summary>Shared state for all screens: connection, vehicle, ECUs, DTCs, data libraries.</summary>
public sealed class DiagContext : ObservableObject
{
    private DiagSession? _session;
    private VehicleProfile _profile = VehicleProfile.MercedesCan11;
    private string _vin = "";

    public DiagContext(Action<string> log)
    {
        Log = log;
        DtcDb = new DtcDatabase();
        Procedures = new ProcedureLibrary();
        LiveDefs = new LiveDefinitionLibrary();
        EcuNames = new EcuNameLibrary();
    }

    public Action<string> Log { get; }

    public DiagSession? Session
    {
        get => _session;
        set
        {
            if (_session != null) _session.Traffic.LineAdded -= OnTrace;
            if (Set(ref _session, value)) Raise(nameof(IsConnected));
            if (_session != null) _session.Traffic.LineAdded += OnTrace;
        }
    }

    public bool IsConnected => _session != null;
    public bool IsDoip => _session?.Kind == TransportKind.DoIP;

    public VehicleProfile Profile { get => _profile; set => Set(ref _profile, value); }
    public string Vin { get => _vin; set => Set(ref _vin, value); }

    public ObservableCollection<EcuInfo> Ecus { get; } = new();
    public ObservableCollection<DtcEntry> Dtcs { get; } = new();

    public DtcDatabase DtcDb { get; }
    public ProcedureLibrary Procedures { get; }
    public LiveDefinitionLibrary LiveDefs { get; }
    public EcuNameLibrary EcuNames { get; }

    /// <summary>Nivel 3. Replaced by an OEM-authorised provider after the data agreement.</summary>
    public ISecurityProvider Security { get; set; } = new NoSecurityProvider();

    /// <summary>Every UDS frame of the current session (for the expert console).</summary>
    public event Action<string>? TraceLine;
    private void OnTrace(string line) => TraceLine?.Invoke(line);

    /// <summary>ECU used for OBD / default when nothing was scanned yet.</summary>
    public EcuInfo DefaultEcu()
    {
        if (Ecus.Count > 0) return Ecus[0];
        if (_session?.Transport is DoipTransport d && d.EntityAddr != 0)
            return new EcuInfo { Address = d.EntityAddr, Name = "Gateway DoIP" };
        return new EcuInfo { Address = Profile.ObdEcu, Name = "Motor (OBD)" };
    }

    /// <summary>ECUs from the last scan, or the default OBD ECU when nothing was scanned.</summary>
    public List<EcuInfo> EcusOrDefault() => Ecus.Count > 0 ? Ecus.ToList() : new List<EcuInfo> { DefaultEcu() };
}
