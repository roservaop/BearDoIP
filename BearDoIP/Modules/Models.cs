using BearDoIP.Core;

namespace BearDoIP.Modules;

public readonly record struct ScanProgress(int Percent, string Message);

/// <summary>A control unit found on the vehicle.</summary>
public sealed class EcuInfo : ObservableObject
{
    private string _name = "";
    private int? _dtcCount;
    private string _state = "";

    public string SystemName { get; init; } = "";
    public bool HasExplicitName { get; init; }
    public int Address { get; init; }

    public string AddressText => Address > 0xFFFF ? $"0x{Address >> 16:X3}/0x{Address & 0xFFFF:X3}"
        : Address > 0xFFF ? $"0x{Address:X4}"
        : Address > 0xFF ? $"0x{Address:X3}"
        : $"0x{Address:X2}";

    public string Name { get => _name; set { if (Set(ref _name, value)) Raise(nameof(Display)); } }

    public int? DtcCount
    {
        get => _dtcCount;
        set { if (Set(ref _dtcCount, value)) Raise(nameof(DtcText)); }
    }

    public string DtcText => _dtcCount switch { null => "—", 0 => "fără coduri", 1 => "1 cod", var n => $"{n} coduri" };

    public string State { get => _state; set => Set(ref _state, value); }

    /// <summary>Part number read at scan time (Mercedes F111, otherwise F187).</summary>
    public string PartNumber { get; set; } = "";

    public List<KeyValuePair<string, string>> Ident { get; set; } = new();

    public string Display => $"{AddressText} · {Name}";
    public override string ToString() => Display;
}

/// <summary>One row of the DTC table.</summary>
public sealed class DtcEntry
{
    public int EcuAddress { get; init; }
    public string EcuText { get; init; } = "";
    public int Raw3 { get; init; }
    public int Status { get; init; }
    public string Code { get; init; } = "";
    public string Ftb { get; init; } = "";
    public string FtbText { get; init; } = "";
    public string Description { get; init; } = "";
    public string StateText { get; init; } = "";
    public bool ViaObd { get; init; }
    public string StatusHex => ViaObd ? "OBD" : $"0x{Status:X2}";
}
