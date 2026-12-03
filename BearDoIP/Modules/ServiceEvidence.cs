using System.Globalization;
using System.IO;

namespace BearDoIP.Modules;

// Offline inspection ONLY. No transport reference and no transmission/replay of captured bytes.
public sealed record EvidenceRow(string Etapa, int Raspunsuri, int Completari, string Observatie);
public sealed class ServiceEvidence
{
    private static readonly int[] ids = [0x0303,0x030E,0x0316,0x0304,0x0305];
    private static readonly string[] labels = ["Reducerea presiunii AdBlue","Comandă supapă dozaj 1","Comandă supapă dozaj 2","Dozare AdBlue 1","Dozare AdBlue 2"];
    private readonly int[] responses = new int[5], completions = new int[5];
    public int AssystPositive { get; private set; }
    public int AssystOther { get; private set; }
    public int AssystSecondPositive { get; private set; }
    public int ScrNegative { get; private set; }
    public long Frames { get; private set; }
    public long Invalid { get; private set; }
    public IReadOnlyList<EvidenceRow> ScrRows => labels.Select((l,i)=>new EvidenceRow(l,responses[i],completions[i],
        completions[i]>0?"Răspuns final observat; necesită confirmare OEM":responses[i]>0?"Activitate, rezultat neconfirmat":"Lipsește din captură")).ToArray();

    public void Observe(string idText,string hex)
    {
        var t=idText.StartsWith("0x",StringComparison.OrdinalIgnoreCase)?idText[2..]:idText;
        if(!uint.TryParse(t,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out uint id)) {Invalid++;return;}
        Frames++;
        if(id!=0x7EC && id!=0x5C1)return;
        byte[] b;
        try { b=Convert.FromHexString(hex); }catch(FormatException){Invalid++;return;}
        if(b.Length<2||b.Length>8||(b[0]>>4)!=0)return;
        int n=b[0]&15;
        if(n<1||n>b.Length-1)return;
        if(id==0x7EC && n>=3 && b[1]==0x7F && b[2]==0x31 && b[3]!=0x78){ScrNegative++;return;}
        if(n<4||b[1]!=0x71)return;
        int rid=(b[3]<<8)|b[4];
        if(id==0x7EC)
        {
            int idx=Array.IndexOf(ids,rid); if(idx<0)return;
            responses[idx]++;
            // Capture-specific observed terminal record, not normative OEM status definition.
            if(n>=7 && b[2]==3 && b[5]==2 && b[6]==0 && b[7]==0x7F)completions[idx]++;
        }
        else if(n>=6 && b[2]==1 && rid==0x0407)
        {
            if(b[5]==0&&b[6]==0)AssystPositive++;else AssystOther++;
        }
        else if(n>=6 && b[2]==1 && rid==0x040A && b[5]==0&&b[6]==0)AssystSecondPositive++;
    }
    public void ReadCsv(string path,CancellationToken ct)
    {
        using var r=new StreamReader(path);
        string header=r.ReadLine()??"";
        if(header.TrimStart('\uFEFF')!="timestamp_adapter_us,can_id,id_bits,dlc,data_hex")throw new InvalidDataException("Format CSV BEAR nerecunoscut.");
        string? line;
        while((line=r.ReadLine())!=null)
        {
            ct.ThrowIfCancellationRequested();
            var fields=line.Split(',');
            if(fields.Length!=5){Invalid++;continue;}
            if(fields[2]!="11"){Frames++;continue;}
            Observe(fields[1],fields[4]);
        }
    }
}
