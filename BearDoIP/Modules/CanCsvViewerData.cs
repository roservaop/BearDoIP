using System.Globalization;
using System.IO;
using Microsoft.VisualBasic.FileIO;

namespace BearDoIP.Modules;

public sealed record CanCsvFrame(int Index,long TimestampUs,double RelativeMs,string CanId,int Bits,int Dlc,string DataHex);
public sealed record CanCsvData(List<CanCsvFrame> Frames,int InvalidRows,int Lines,string FileName)
{
    public int UniqueIds=>Frames.Select(x=>(x.CanId,x.Bits)).Distinct().Count();
}
/// <summary>Passive file viewer. No diagnostic transport or sending API.</summary>
public static class CanCsvViewerData
{
    public static CanCsvData Read(string path,CancellationToken ct=default)
    {
        if(new FileInfo(path).Length>128L*1024*1024)throw new FormatException("Fișierul depășește 128 MB; separă captura pentru analiză.");
        using var parser=new TextFieldParser(path,System.Text.Encoding.UTF8,true);
        parser.SetDelimiters(",");parser.HasFieldsEnclosedInQuotes=true;
        var h=parser.ReadFields()??throw new FormatException("CSV gol.");
        if(!h.Select(x=>x.Trim().TrimStart('\uFEFF').ToLowerInvariant()).SequenceEqual(new[]{"timestamp_adapter_us","can_id","id_bits","dlc","data_hex"}))
            throw new FormatException("Alege un CSV CAN brut înregistrat cu BEAR CAN Recorder. Jurnalul UDS LIVE se deschide în Import CSV (citiri).");
        var frames=new List<CanCsvFrame>();int invalid=0,lines=0;long? first=null;
        while(!parser.EndOfData)
        {
            ct.ThrowIfCancellationRequested();
            if(++lines>3_000_000)throw new FormatException("Captura depășește 3 milioane de linii; separă fișierul. Nu se trunchiază automat.");
            string[]? f;
            try{f=parser.ReadFields();}catch(MalformedLineException){invalid++;continue;}
            if(f==null||f.Length!=5){invalid++;continue;}
            var idText=f[1].Trim();
            if(idText.StartsWith("0x",StringComparison.OrdinalIgnoreCase))idText=idText[2..];
            if(!long.TryParse(f[0],NumberStyles.None,CultureInfo.InvariantCulture,out long ts)||ts<0||
               !int.TryParse(f[2],out int bits)||bits is not (11 or 29)||
               !uint.TryParse(idText,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out uint id)||id>(bits==11?0x7FFu:0x1FFFFFFFu)||
               !int.TryParse(f[3],out int dlc)||dlc<0||dlc>8)
            {invalid++;continue;}
            string data=f[4].Trim().Replace(" ","");
            if(data.Length!=dlc*2||!data.All(Uri.IsHexDigit)){invalid++;continue;}
            first??=ts;
            frames.Add(new(lines,ts,(ts-first.Value)/1000d,id.ToString(bits==11?"X3":"X8"),bits,dlc,data.ToUpperInvariant()));
        }
        return new(frames,invalid,lines,Path.GetFileName(path));
    }
    public static List<CanCsvFrame> Filter(CanCsvData data,string ids,int bits)
    {
        var parsed=new HashSet<uint>();
        foreach(var part in ids.Split(new[]{',',';',' ','/'},StringSplitOptions.RemoveEmptyEntries))
        {
            var s=part.Trim();
            if(s.StartsWith("0x",StringComparison.OrdinalIgnoreCase))s=s[2..];
            if(!uint.TryParse(s,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out var id)||id>0x1FFFFFFF)
                throw new FormatException("ID CAN invalid. Exemplu: 7E0,7E8.");
            parsed.Add(id);
        }
        return data.Frames.Where(x=>(bits==0||x.Bits==bits)&&(parsed.Count==0||parsed.Contains(uint.Parse(x.CanId,NumberStyles.HexNumber,CultureInfo.InvariantCulture)))).ToList();
    }
}
public static class CanCsvViewerTests
{
    public static void Run(Action<bool,string> check)
    {
        string p=Path.GetTempFileName();
        try
        {
            var lines=new List<string>{"timestamp_adapter_us,can_id,id_bits,dlc,data_hex"};
            for(int i=0;i<1982;i++)
                lines.Add($"{10000+i*100},{(i<1900?"0x7E0":"0x18FEF100")},{(i<1900?11:29)},8,0001020304050607");
            File.WriteAllLines(p,lines);
            var d=CanCsvViewerData.Read(p);
            check(d.Frames.Count==1982&&d.InvalidRows==0&&d.UniqueIds==2,"Complete CSV viewer preserves all 1982 synthetic frames");
            check(CanCsvViewerData.Filter(d,"",11).Count==1900&&CanCsvViewerData.Filter(d,"",29).Count==82,"CSV viewer both identifier widths");
            check(CanCsvViewerData.Filter(d,"0x7E0",0).Count==1900,"CSV viewer ID filter");
            check(d.Frames[1].RelativeMs==0.1,"CSV viewer timestamp");
            File.AppendAllText(p,"123,0x800,11,8,0001020304050607\n");
            check(CanCsvViewerData.Read(p).InvalidRows==1,"CSV viewer reports invalid identifier");
        }
        finally{File.Delete(p);}
    }
}
