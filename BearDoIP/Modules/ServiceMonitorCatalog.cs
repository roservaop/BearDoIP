namespace BearDoIP.Modules;

// Fixed read-only catalog based on the V2.5 W907 definitions. No executable OEM procedures.
public sealed record MonitorMetric(int Did, string Name, string Unit, int Length, double Scale, bool Signed = false)
{
    public double? Decode(byte[]? data)
    {
        if (data == null || data.Length < Length || Length is < 1 or > 4) return null;
        long raw = 0;
        for (int i = 0; i < Length; i++) raw = (raw << 8) | data[i];
        if (Signed && (raw & (1L << (Length * 8 - 1))) != 0) raw -= 1L << (Length * 8);
        return raw * Scale;
    }
    public string Label => $"{Name} [{Unit}] · {Did:X4}";
    public override string ToString() => Label;
}
public sealed record MonitorSpec(string Id, string Title, int Ecu, string Variant, IReadOnlyList<MonitorMetric> Metrics);
public static class ServiceMonitorCatalog
{
    static readonly MonitorMetric Pressure = new(0x601B, "Presiune AdBlue TEST", "bar", 2, 1.0/1024, true);
    static readonly MonitorMetric Pump = new(0x6135, "Pompă – valoare brută TEST", "raw", 2, 1);
    static readonly MonitorMetric Level = new(0x6008, "Nivel AdBlue TEST", "%", 1, 100.0/255);
    static readonly MonitorMetric Quantity = new(0x6009, "Cantitate AdBlue TEST", "L", 2, 1.0/1024);
    static readonly MonitorMetric Dose1 = new(0x4001, "Dozator 1 – comandă prescrisă TEST", "%", 2, 100.0/16384);
    static readonly MonitorMetric Dose2 = new(0x4006, "Dozator 2 – comandă prescrisă TEST", "%", 2, 100.0/16384);
    static readonly MonitorMetric Mileage = new(0x0200, "Kilometraj IC", "km", 3, 1);
    static readonly MonitorMetric[] Dpf = [
        new(0x7928, "Umplere DPF TEST", "%", 2, .125),
        new(0xC292, "Funingine C292 TEST", "g", 2, .001),
        new(0x9EA0, "Funingine 9EA0 TEST", "g", 2, .001),
        new(0xA0BC, "Distanță de la regenerare TEST", "km", 2, .0125),
        new(0x5009, "Kilometraj CDI corelat", "km", 4, .1),
        new(0xA0CC, "Kilometraj ultima regenerare corelat", "km", 4, .001),
        new(0xC479, "Parcurs de la înlocuire DPF TEST", "km", 4, .001),
        new(0xC47A, "Combustibil de la înlocuire DPF corelat", "L", 4, .001)];
    public static MonitorSpec? Find(string id) => id switch
    {
        "w907_l2_scr_pump_check" => new(id,"Pompă AdBlue – monitorizare",0x07E407EC,"001D30",[Pressure,Pump,Level]),
        "w907_l2_scr_injectors_check" => new(id,"Dozatoare AdBlue – monitorizare",0x07E407EC,"001D30",[Dose1,Dose2,Pressure]),
        "w907_l2_adblue_check" => new(id,"SCR – verificare înainte/după reparație",0x07E407EC,"001D30",[Pressure,Level,Quantity,Dose1,Dose2]),
        "w907_l2_dpf_om654_check" => new(id,"DPF OM654 – verificare înainte/după înlocuire",0x07E007E8,"00223F",Dpf),
        "w907_l2_assyst_check" => new(id,"ASSYST – verificare kilometraj",0x064105C1,"00C80D",[Mileage]),
        "w907_om654_mrd1_readonly_r2" => new(id,"CDI OM654 – monitorizare DPF",0x07E007E8,"00223F",Dpf),
        "w907_om654_udcm2_readonly_r2" => new(id,"UDCM2 – monitorizare",0x07E407EC,"001D30",[Pressure,Level,Quantity,Pump,Dose1,Dose2]),
        _ => null
    };
}
