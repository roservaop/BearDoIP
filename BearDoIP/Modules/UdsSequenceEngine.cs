using System.Diagnostics;
using System.Globalization;
using System.IO;
using BearDoIP.Uds;

namespace BearDoIP.Modules;

public sealed class UdsSequenceStep
{
    public string Address { get; set; } = "7E0/7E8";
    public string Request { get; set; } = "22 F1 00";
    public int DelayMs { get; set; } = 250;
    public int TimeoutMs { get; set; } = 1000;
    public string Expected { get; set; } = "";
    public string Label { get; set; } = "";
    public string OriginalResponse {get;set;}="";
    public UdsSequenceStep Copy()=>new(){Address=Address,Request=Request,DelayMs=DelayMs,TimeoutMs=TimeoutMs,Expected=Expected,Label=Label,OriginalResponse=OriginalResponse};
}
public sealed record SequenceItem(int Address,byte[] Request,int DelayMs,int TimeoutMs,byte[] Expected,string Label,byte[] Original);
public sealed record SequenceEvent(string Utc,int Cycle,int Step,string Direction,string Address,string Hex,string Status,long Milliseconds,string Label,string OriginalRx="",string Comparison="");
public sealed record SequenceResult(int Passed,int Failed,bool Cancelled);
public static class UdsSequenceEngine
{
    public const string Header="BEAR-UDS-READ/1";
    public const string Header2="BEAR-UDS-READ/2";
    public static bool IsReadOnly(byte[] q) => q switch
    {
        [0x22,_,_] => true,
        [0x19,0x01,_] or [0x19,0x02,_] => true,
        [0x3E,0x00] => true,
        [0x01,_] or [0x09,0x02] or [0x09,0x0A] => true,
        _=>false
    };
    public static SequenceItem[] Validate(IEnumerable<UdsSequenceStep> rows,bool is29)
    {
        var a=rows.ToArray();
        if(a.Length<1 || a.Length>200)throw new FormatException("Pachetul trebuie să conțină 1–200 mesaje.");
        return a.Select((x,i)=>{
            int Addr(string s)
            {
                if(!int.TryParse(s.Trim().Replace("0x","",StringComparison.OrdinalIgnoreCase),NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out int v))
                    throw new FormatException($"Pas {i+1}: adresă invalidă.");
                return v;
            }
            int target;
            var parts=x.Address.Split('/');
            if(is29)
            {
                if(parts.Length!=1 || (target=Addr(parts[0])) is <=0 or >255 || target is 0x33 or 0xF1)
                    throw new FormatException($"Pas {i+1}: adresă fizică ECU 29-bit invalidă.");
            }
            else
            {
                if(parts.Length!=2)throw new FormatException($"Pas {i+1}: folosește perechea TX/RX.");
                int tx=Addr(parts[0]),rx=Addr(parts[1]);
                if(tx is <=0 or >0x7FF || rx is <=0 or >0x7FF || tx==rx || tx==0x7DF || rx==0x7DF)
                    throw new FormatException($"Pas {i+1}: pereche fizică CAN invalidă.");
                target=(tx<<16)|rx;
            }
            var req=HexUtil.Parse(x.Request);var expect=HexUtil.Parse(x.Expected);
            if(x.OriginalResponse.Length>13000)throw new FormatException("Referință RX prea mare.");
            var original=HexUtil.Parse(x.OriginalResponse);
            if(original.Length>4095)throw new FormatException("Referință RX prea mare.");
            if(!IsReadOnly(req))throw new FormatException($"Pas {i+1}: serviciul nu este permis în editorul de citire.");
            if(expect.Length>64 || x.DelayMs<100 || x.DelayMs>10000 || x.TimeoutMs<100 || x.TimeoutMs>5000 ||
                x.Label.Length>150 || x.Label.Contains('|') || x.Label.Contains('\r') || x.Label.Contains('\n'))
                throw new FormatException($"Pas {i+1}: parametri în afara limitelor (delay 100–10000, timeout 100–5000 ms).");
            return new SequenceItem(target,req,x.DelayMs,x.TimeoutMs,expect,x.Label,original);
        }).ToArray();
    }
    public static string Serialize(IEnumerable<UdsSequenceStep> rows)
    {
        return string.Join("\n",new[]{Header2,"# TX/RX | UDS HEX | delay_ms | timeout_ms | prefix RX | etichetă | referință RX"}
            .Concat(rows.Select(x=>$"{x.Address.Trim()}|{x.Request.Trim()}|{x.DelayMs.ToString(CultureInfo.InvariantCulture)}|{x.TimeoutMs.ToString(CultureInfo.InvariantCulture)}|{x.Expected.Trim()}|{x.Label.Trim()}|{x.OriginalResponse.Trim()}")));
    }
    public static List<UdsSequenceStep> Parse(string txt)
    {
        if(txt.Length>100000)throw new FormatException("TXT prea mare.");
        var lines=txt.Split('\n').Select(x=>x.Trim()).Where(x=>x.Length>0&&!x.StartsWith('#')).ToArray();
        if(lines.Length<2||lines.Length>201||(lines[0]!=Header&&lines[0]!=Header2))throw new FormatException("Antet sau număr de mesaje invalid.");
        var rows=new List<UdsSequenceStep>();
        foreach(var line in lines.Skip(1))
        {
            var p=line.Split('|');
            if(p.Length!=(lines[0]==Header2?7:6)||!int.TryParse(p[2],NumberStyles.None,CultureInfo.InvariantCulture,out int d)||
                !int.TryParse(p[3],NumberStyles.None,CultureInfo.InvariantCulture,out int t))throw new FormatException("Linie TXT invalidă: "+(rows.Count+1));
            rows.Add(new(){Address=p[0].Trim(),Request=p[1].Trim(),DelayMs=d,TimeoutMs=t,Expected=p[4].Trim(),Label=p[5].Trim(),OriginalResponse=p.Length==7?p[6].Trim():""});
        }
        return rows;
    }
    public static bool Matches(byte[] q,UdsResponse r,byte[] expected)
    {
        if(!r.Positive || r.Raw.Length==0 || r.Raw[0]!=(byte)(q[0]+0x40))return false;
        int n=q[0]==0x22?3:2;
        if(r.Raw.Length<n || !r.Raw.Skip(1).Take(n-1).SequenceEqual(q.Skip(1).Take(n-1)))return false;
        if(q[0]==0x22 && r.Raw.Length<4)return false;
        return r.Raw.AsSpan().StartsWith(expected);
    }
    public static SequenceResult Run(UdsClient uds,IEnumerable<UdsSequenceStep> rows,bool is29,int cycles,bool stopOnError,Action<SequenceEvent> emit,CancellationToken ct)
    {
        // Revalidate at the execution boundary, not just during import or editing.
        var steps=Validate(rows,is29);
        if(cycles is <1 or >20 || steps.Length*cycles>1000)throw new FormatException("Maximum 1000 cereri per rulare.");
        int passed=0,failed=0;
        for(int c=1;c<=cycles;c++)
        for(int i=0;i<steps.Length;i++)
        {
            if(ct.IsCancellationRequested)return new(passed,failed,true);
            var s=steps[i];
            string a=is29?$"{s.Address:X2}":$"{s.Address>>16:X3}/{s.Address&0xFFFF:X3}";
            void Event(string direction,string hex,string status,long ms,string comparison="")=>emit(new(DateTime.UtcNow.ToString("O"),c,i+1,direction,a,hex,status,ms,s.Label,direction=="RX"?HexUtil.Of(s.Original):"",comparison));
            if(!uds.TrySelect(s.Address,_=>{}))
            {
                failed++;Event("ERR","","Selectare ECU nereușită",0);
                if(stopOnError)return new(passed,failed,false);
                if(ct.WaitHandle.WaitOne(s.DelayMs))return new(passed,failed,true);
                continue;
            }
            if(ct.IsCancellationRequested)return new(passed,failed,true);
            Event("TX",HexUtil.Of(s.Request),"",0);
            var sw=Stopwatch.StartNew();
            var r=uds.Send(s.Request,s.TimeoutMs);
            bool ok=Matches(s.Request,r,s.Expected);
            if(ok)passed++;else failed++;
            Event("RX",r.ToHex(),ok?"OK":r.Positive?"Răspuns nepotrivit":r.Describe(),sw.ElapsedMilliseconds,
                Compare(s.Original,r,ok));
            if(ct.IsCancellationRequested)return new(passed,failed,true);
            if(!ok&&stopOnError)return new(passed,failed,false);
            if(ct.WaitHandle.WaitOne(s.DelayMs))return new(passed,failed,true);
        }
        return new(passed,failed,false);
    }
    public static string Compare(byte[] original,UdsResponse response,bool valid)=>
        original.Length==0?"Fără referință":!valid?"Răspuns nevalid":original.SequenceEqual(response.Raw)?"Identic":"Diferit (poate fi valoare dinamică)";
    public static string Csv(SequenceEvent e)
    {
        static string Q(string s)=>"\""+s.Replace("\"","\"\"")+"\"";
        return string.Join(",",Q(e.Utc),e.Cycle,e.Step,Q(e.Direction),Q(e.Address),Q(e.Hex),Q(e.Status),e.Milliseconds,Q(e.Label),Q(e.OriginalRx),Q(e.Comparison));
    }
}
public static class UdsSequenceTests
{
    public static void Run(Action<bool,string> check)
    {
        var row=new UdsSequenceStep{Address="600/580",Request="22 F1 00",Expected="62 F1 00",Label="identificare"};
        var imported=UdsSequenceEngine.Parse(UdsSequenceEngine.Serialize(new[]{row}));
        check(UdsSequenceEngine.Validate(imported,false).Single().Address==0x06000580,"Sequence TXT round trip");
        check(UdsSequenceEngine.Matches([0x22,0xF1,0x00],new UdsResponse([0x62,0xF1,0,0,0x85,0x10],true),[0x62,0xF1,0]),"Sequence matching DID");
        check(!UdsSequenceEngine.Matches([0x22,0xF1,0],new UdsResponse([0x62,0xF1,1,0],true),[]),"Sequence rejects wrong DID");
        check(!UdsSequenceEngine.Matches([0x22,0xF1,0],new UdsResponse([0x62,0xF1,0],true),[]),"Sequence rejects empty DID data");
        check(!UdsSequenceEngine.IsReadOnly([0x2F,0,0,0])&&!UdsSequenceEngine.IsReadOnly([0x31,1,0,0])&&!UdsSequenceEngine.IsReadOnly([0x27,1])&&!UdsSequenceEngine.IsReadOnly([0x14,0xFF,0xFF,0xFF]),"Sequence blocks active services");
        var bad=row.Copy();bad.Request="2F 00 00 00";
        bool rejected=false;try{UdsSequenceEngine.Validate(new[]{row,bad},false);}catch(FormatException){rejected=true;}
        check(rejected,"Sequence validates entire batch before transmission");
        using var fake=new SequenceTestTransport();
        var uds=new UdsClient(fake){Is29Default=false};
        var events=new List<SequenceEvent>();
        var next=row.Copy();next.Address="7E0/7E8";
        var result=UdsSequenceEngine.Run(uds,new[]{row,next},false,1,true,events.Add,CancellationToken.None);
        check(result.Passed==2&&events.Count==4&&fake.Targets.SequenceEqual(new[]{0x06000580,0x07E007E8}),"Sequence multiple physical ECU targets and TX/RX");
        fake.Fail=true;events.Clear();
        result=UdsSequenceEngine.Run(uds,new[]{row,next},false,1,true,events.Add,CancellationToken.None);
        check(result.Failed==1&&events.Count==2,"Sequence stops on negative response");
        using var cts=new CancellationTokenSource();
        fake.Fail=false;events.Clear();
        result=UdsSequenceEngine.Run(uds,new[]{row,next},false,1,true,e=>{events.Add(e);if(e.Direction=="RX")cts.Cancel();},cts.Token);
        check(result.Cancelled&&events.Count==2,"Sequence cancellation before next request");
    }
    private sealed class SequenceTestTransport : BearDoIP.Transport.IUdsTransport
    {
        public List<int> Targets {get;}=new();
        public bool Fail;
        public string Name=>"TEST";
        public bool Open()=>true;
        public void SetTarget(int ecuAddress,bool is29bit=true)=>Targets.Add(ecuAddress);
        public byte[] Request(byte[] uds,int timeoutMs=3000)=>Fail?[0x7F,0x22,0x31]:[0x62,uds[1],uds[2],0x00];
        public void Dispose(){}
    }
}
