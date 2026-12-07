using System.Globalization;
using System.IO;
using Microsoft.VisualBasic.FileIO;
using BearDoIP.Uds;

namespace BearDoIP.Modules;

public sealed record ImportedRead(double TimeMs,string Address,string Request,string Response,double ResponseMs,double? GapMs,int DelayMs,string Prefix)
{
    public long SourceTimeUs {get;init;}
    public string Ecu {get;init;}="";
    public UdsSequenceStep ToStep()=>new(){Address=Address,Request=Request,Expected=Prefix,DelayMs=DelayMs,TimeoutMs=2000,Label=Ecu.Length>0?Ecu:"Import CSV citire",OriginalResponse=Response};
}
public sealed record CsvImportResult(string Format,int Lines,int Filtered,int Completed,int Excluded,int Unmatched,int Invalid,bool Truncated,List<ImportedRead> Reads);

/// <summary>Offline only. Explicit physical pair; classical CAN normal addressing.
/// Never exports captured writes, security payloads, or unconfirmed requests.</summary>
public static class UdsCsvImport
{
    public sealed record PairEvidence(string Address,int Count,string F100,string Vin,string Name);
    public sealed record AutoResult(List<PairEvidence> Pairs,List<ImportedRead> Reads,int Lines,int Ambiguous,int Invalid,bool Truncated);
    private sealed record Packet(long Start,long End,byte[] Data);
    private sealed class Assembler
    {
        private List<byte>? data;
        private int total,seq;
        private long start,last;
        public int Invalid;
        public void Reset(){if(data!=null)Invalid++;data=null;}
        public Packet? Add(long time,byte[] b)
        {
            if(data!=null && (time<last||time-last>2_000_000))Reset();
            if(b.Length==0){Invalid++;return null;}
            int kind=b[0]>>4;
            if(kind==3)return null; // flow control, not a UDS payload
            if(kind==0)
            {
                Reset();
                int n=b[0]&15;
                if(n==0||n>b.Length-1){Invalid++;return null;}
                return new(time,time,b[1..(n+1)]);
            }
            if(kind==1)
            {
                Reset();
                if(b.Length!=8){Invalid++;return null;}
                total=((b[0]&15)<<8)|b[1];
                if(total<=7||total>4095){Invalid++;return null;}
                data=new(b.Skip(2));start=last=time;seq=1;return null;
            }
            if(kind!=2||data==null||b.Length<2||(b[0]&15)!=seq){Reset();Invalid++;return null;}
            int remaining=total-data.Count;
            if(remaining>b.Length-1 && b.Length!=8){Reset();return null;}
            data.AddRange(b.Skip(1).Take(remaining));seq=(seq+1)&15;last=time;
            if(data.Count!=total)return null;
            var p=new Packet(start,time,data.ToArray());data=null;return p;
        }
    }
    private sealed record Match(Packet Q,Packet R);
    private static bool IsUdsHeader(string[] h) =>
        (h.Length==9||h.Length==11) && h.Take(9).SequenceEqual(new[]{"utc","cycle","step","direction","address","hex","status","elapsed_ms","label"}) &&
        (h.Length==9||h.Skip(9).SequenceEqual(new[]{"original_rx","comparison"}));
    private sealed record Observed(string Pair,Packet Q,Packet R);
    private static bool Physical(int tx,int rx)=>tx>0&&tx<=0x7FF&&rx>0&&rx<=0x7FF&&tx!=rx&&tx!=0x7DF&&rx!=0x7DF;
    private static string Pair(int tx,int rx)=>$"{tx:X3}/{rx:X3}";
    // Candidate evidence only: classic CAN normal addressing, unique echo correlation, bounded latency.
    // No captured write/authentication payload is retained or transferred.
    public static AutoResult Discover(string path,CancellationToken ct=default)
    {
        if(new FileInfo(path).Length>128L*1024*1024)throw new FormatException("CSV depășește 128 MB.");
        using var parser=new TextFieldParser(path,System.Text.Encoding.UTF8,true);
        parser.SetDelimiters(",");parser.HasFieldsEnclosedInQuotes=true;
        var h=(parser.ReadFields()??throw new FormatException("CSV gol.")).Select(x=>x.Trim().TrimStart('\uFEFF').ToLowerInvariant()).ToArray();
        bool raw=h.SequenceEqual(new[]{"timestamp_adapter_us","can_id","id_bits","dlc","data_hex"});
        if(!raw&&!IsUdsHeader(h))throw new FormatException("Format CSV BEAR necunoscut.");
        var assemblers=new Dictionary<int,Assembler>();
        var pending=new Dictionary<int,Packet>();
        var direct=new Dictionary<string,Packet>(StringComparer.OrdinalIgnoreCase);
        var observed=new List<Observed>();int lines=0,ambiguous=0,invalid=0;bool truncated=false;long last=-1;
        void Add(string pair,Packet q,Packet r)
        {
            if(observed.Count>=20000){truncated=true;return;}
            observed.Add(new(pair,q,r));
        }
        void Clear(){pending.Clear();direct.Clear();foreach(var a in assemblers.Values)a.Reset();}
        while(!parser.EndOfData)
        {
            ct.ThrowIfCancellationRequested();
            if(++lines>3_000_000){truncated=true;break;}
            string[]? f;
            try{f=parser.ReadFields();}catch(MalformedLineException){invalid++;Clear();continue;}
            if(f==null||f.Length!=h.Length){invalid++;Clear();continue;}
            try
            {
                if(raw)
                {
                    if(f[2]!="11")continue;
                    if(!int.TryParse(f[1].StartsWith("0x",StringComparison.OrdinalIgnoreCase)?f[1][2..]:f[1],NumberStyles.HexNumber,CultureInfo.InvariantCulture,out int id)||id<=0||id>0x7FF||id==0x7DF)continue;
                    if(!long.TryParse(f[0],NumberStyles.None,CultureInfo.InvariantCulture,out long time)||time<0||time>long.MaxValue/2)throw new FormatException();
                    if(time<last){Clear();invalid++;}last=time;
                    if(!int.TryParse(f[3],out int dlc)||dlc<1||dlc>8||f[4].Length>24)throw new FormatException();
                    var bytes=HexUtil.Parse(f[4]);if(bytes.Length!=dlc)throw new FormatException();
                    // Avoid allocating assemblers for ordinary frames unless they could be diagnostic.
                    if(!assemblers.TryGetValue(id,out var a))
                    {
                        if(bytes[0]>>4>1)continue;
                        a=new();assemblers[id]=a;
                    }
                    var p=a.Add(time,bytes);if(p==null)continue;
                    pending.Remove(id);
                    if(UdsSequenceEngine.IsReadOnly(p.Data)){pending[id]=p;continue;}
                    if(p.Data.Length==0||p.Data[0] is not (0x62 or 0x59 or 0x7E or 0x41 or 0x49 or 0x7F))continue;
                    var candidates=pending.Where(k=>Physical(k.Key,id)&&p.Start>=k.Value.End&&p.Start-k.Value.End<=2_000_000&&
                        (UdsSequenceEngine.Matches(k.Value.Data,UdsResponse.From(k.Value.Data[0],p.Data),[]) ||
                        (p.Data.Length==3&&p.Data[0]==0x7F&&p.Data[1]==k.Value.Data[0]))).ToArray();
                    if(candidates.Length!=1){if(candidates.Length>1){ambiguous++;foreach(var k in candidates)pending.Remove(k.Key);}continue;}
                    var c=candidates[0];
                    if(p.Data[0]==0x7F&&p.Data[2]==0x78)continue;
                    pending.Remove(c.Key);
                    if(p.Data[0]!=0x7F)Add(Pair(c.Key,id),c.Value,p);
                }
                else
                {
                    int addr=HexUtil.ParseAddr(f[4]);int tx=addr>>16,rx=addr&0xFFFF;
                    if(!Physical(tx,rx))continue;
                    if(!DateTimeOffset.TryParse(f[0],CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out var stamp)||f[5].Length>13000)throw new FormatException();
                    long time=stamp.UtcDateTime.Ticks/10;
                    if(time<last){Clear();invalid++;}last=time;
                    var p=new Packet(time,time,HexUtil.Parse(f[5]));string pair=Pair(tx,rx);
                    if(f[3]=="TX"){direct.Remove(pair);if(UdsSequenceEngine.IsReadOnly(p.Data))direct[pair]=p;}
                    else if(f[3]=="RX"&&direct.Remove(pair,out var q)&&p.Start>=q.End&&p.End-q.End<=35_000_000&&UdsSequenceEngine.Matches(q.Data,UdsResponse.From(q.Data[0],p.Data),[]))Add(pair,q,p);
                    else if(f[3]!="RX")direct.Remove(pair);
                }
            }
            catch(FormatException){invalid++;Clear();}
        }
        // Raw evidence requires two coherent exchanges or an F100 identity with three data bytes.
        var groups=observed.GroupBy(x=>x.Pair).Where(g=>!raw||g.Count()>=2||g.Any(x=>x.Q.Data.SequenceEqual(new byte[]{0x22,0xF1,0})&&x.R.Data.Length>=6)).ToArray();
        // Reject competing routes in automatic mode; manual import remains available.
        var conflicts=groups.Select(g=>g.Key).Where(k=>groups.Any(g=>g.Key!=k&&(g.Key.Split('/')[0]==k.Split('/')[0]||g.Key.Split('/')[1]==k.Split('/')[1]))).ToHashSet();
        ambiguous+=conflicts.Count;
        var accepted=groups.Where(g=>!conflicts.Contains(g.Key)).ToArray();
        string VinOf(Observed x)
        {
            if(!x.Q.Data.SequenceEqual(new byte[]{0x22,0xF1,0x90})||x.R.Data.Length<20)return "";
            var s=System.Text.Encoding.ASCII.GetString(x.R.Data,3,17);
            return s.All(c=>char.IsAsciiLetterOrDigit(c)&&char.ToUpperInvariant(c) is not ('I' or 'O' or 'Q'))?s:"";
        }
        var vins=accepted.SelectMany(g=>g).Select(VinOf).Where(x=>x.Length==17).Distinct().ToArray();
        string vin=vins.Length==1?vins[0]:"";
        var pairs=new List<PairEvidence>();var reads=new List<ImportedRead>();
        long origin=accepted.SelectMany(g=>g).Select(x=>x.Q.Start).DefaultIfEmpty(0).Min();
        foreach(var g in accepted)
        {
            var f100s=g.Where(x=>x.Q.Data.SequenceEqual(new byte[]{0x22,0xF1,0})&&x.R.Data.Length>=6).Select(x=>Convert.ToHexString(x.R.Data.AsSpan(3,3))).Distinct().ToArray();
            string f100=f100s.Length==1?f100s[0]:"";
            int addr=HexUtil.ParseAddr(g.Key);byte[]? identity=f100.Length==6?Convert.FromHexString(f100):null;
            string name=BearDoIP.Core.W177Identity.ConfirmedName(vin,addr,identity)??
                (BearDoIP.Core.W907Identity.IsKnownVin(vin)?BearDoIP.Core.W907Identity.ConfirmedName(addr,identity):null)??"ECU "+g.Key;
            pairs.Add(new(g.Key,g.Count(),f100,vin,name));
            foreach(var m in g)
            {
                int n=m.Q.Data[0]==0x22?3:2;
                reads.Add(new((m.Q.Start-origin)/1000d,g.Key,HexUtil.Of(m.Q.Data),HexUtil.Of(m.R.Data),(m.R.End-m.Q.End)/1000d,null,250,HexUtil.Of(m.R.Data.Take(n).ToArray())){SourceTimeUs=m.Q.Start,Ecu=name});
            }
        }
        reads=reads.OrderBy(x=>x.SourceTimeUs).ToList();
        return new(pairs.OrderBy(x=>x.Address).ToList(),reads,lines,ambiguous,invalid,truncated);
    }
    public static UdsSequenceStep[] ToChronologicalSteps(IEnumerable<ImportedRead> selected)
    {
        var a=selected.OrderBy(x=>x.SourceTimeUs).ToArray();
        return a.Select((r,i)=>{
            var s=r.ToStep();
            if(i+1<a.Length)s.DelayMs=(int)Math.Clamp(Math.Round((a[i+1].SourceTimeUs-r.SourceTimeUs)/1000d-r.ResponseMs),100,10000);
            return s;
        }).ToArray();
    }
    public static CsvImportResult Read(string path,string address,CancellationToken ct=default)
    {
        var route=UdsSequenceEngine.Validate(new[]{new UdsSequenceStep{Address=address}},false).Single().Address;
        int tx=route>>16,rx=route&0xFFFF;
        string pair=$"{tx:X3}/{rx:X3}";
        if(new FileInfo(path).Length>128L*1024*1024)throw new FormatException("CSV depășește 128 MB; separă captura.");
        using var parser=new TextFieldParser(path,System.Text.Encoding.UTF8,true);
        parser.SetDelimiters(",");parser.HasFieldsEnclosedInQuotes=true;
        var header=parser.ReadFields()??throw new FormatException("CSV gol.");
        var h=header.Select(x=>x.Trim().TrimStart('\uFEFF').ToLowerInvariant()).ToArray();
        bool raw=h.SequenceEqual(new[]{"timestamp_adapter_us","can_id","id_bits","dlc","data_hex"});
        bool uds=IsUdsHeader(h);
        if(!raw&&!uds)throw new FormatException("Format neacceptat. Folosește CSV CAN Recorder BEAR sau jurnal UDS Sequence.");
        var t=new Assembler();var r=new Assembler();
        Packet? pending=null;
        int lines=0,filtered=0,completed=0,excluded=0,unmatched=0,invalid=0;
        bool truncated=false;long origin=-1,last=-1;var matches=new List<Match>();
        void Forget(){if(pending!=null)unmatched++;pending=null;}
        void Consume(bool request,Packet p)
        {
            if(request)
            {
                Forget();
                if(!UdsSequenceEngine.IsReadOnly(p.Data)){excluded++;return;}
                pending=p;return;
            }
            if(pending==null)return;
            var q=pending;
            if(p.Start<q.End||p.End-q.End>35_000_000){Forget();return;}
            if(p.Data.Length==3&&p.Data[0]==0x7F&&p.Data[1]==q.Data[0]&&p.Data[2]==0x78)return;
            var resp=UdsResponse.From(q.Data[0],p.Data);
            if(!UdsSequenceEngine.Matches(q.Data,resp,Array.Empty<byte>())){Forget();return;}
            completed++;
            if(matches.Count<5000)matches.Add(new(q,p));else truncated=true;
            pending=null;
        }
        while(!parser.EndOfData)
        {
            ct.ThrowIfCancellationRequested();
            if(++lines>3_000_000){truncated=true;break;}
            string[]? f;
            try{f=parser.ReadFields();}catch(MalformedLineException){invalid++;Forget();t.Reset();r.Reset();continue;}
            if(f==null||f.Length!=h.Length){invalid++;Forget();t.Reset();r.Reset();continue;}
            long time;bool request;byte[] payload;
            try
            {
                if(raw)
                {
                    if(f[2]!="11")continue;
                    if(!int.TryParse(f[1].StartsWith("0x",StringComparison.OrdinalIgnoreCase)?f[1][2..]:f[1],NumberStyles.HexNumber,CultureInfo.InvariantCulture,out int id))throw new FormatException();
                    if(id!=tx&&id!=rx)continue;
                    if(!long.TryParse(f[0],NumberStyles.None,CultureInfo.InvariantCulture,out time)||time<0||time>long.MaxValue/2)throw new FormatException();
                    if(!int.TryParse(f[3],out int dlc)||dlc<1||dlc>8||f[4].Length>24)throw new FormatException();
                    payload=HexUtil.Parse(f[4]);if(payload.Length!=dlc)throw new FormatException();
                    request=id==tx;
                }
                else
                {
                    if(!string.Equals(f[4],pair,StringComparison.OrdinalIgnoreCase))continue;
                    if(!DateTimeOffset.TryParse(f[0],CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out var stamp))throw new FormatException();
                    time=stamp.UtcDateTime.Ticks/10;
                    if(f[3]!="TX"&&f[3]!="RX"){Forget();continue;}
                    request=f[3]=="TX";
                    if(f[5].Length>13000)throw new FormatException();
                    payload=HexUtil.Parse(f[5]);
                }
            }
            catch(FormatException){invalid++;Forget();t.Reset();r.Reset();continue;}
            filtered++;
            if(origin<0)origin=time;
            if(time<last){invalid++;Forget();t.Reset();r.Reset();origin=time;}
            last=time;
            if(raw){var p=(request?t:r).Add(time,payload);if(p!=null)Consume(request,p);}
            else Consume(request,new Packet(time,time,payload));
        }
        Forget();t.Reset();r.Reset();
        var rows=new List<ImportedRead>();
        long first=matches.Count>0?matches[0].Q.Start:0;
        for(int i=0;i<matches.Count;i++)
        {
            var m=matches[i];var q=m.Q.Data;var a=m.R.Data;
            double? gap=i+1<matches.Count?Math.Max(0,(matches[i+1].Q.Start-m.R.End)/1000d):null;
            int delay=gap.HasValue?(int)Math.Clamp(Math.Round(gap.Value),100,10000):250;
            // SID/DID prefix only; no stale measured value required.
            int prefix=q[0]==0x22?3:2;
            rows.Add(new(Math.Max(0,(m.Q.Start-first)/1000d),pair,HexUtil.Of(q),HexUtil.Of(a),Math.Max(0,(m.R.End-m.Q.End)/1000d),gap,delay,HexUtil.Of(a.Take(prefix).ToArray())){SourceTimeUs=m.Q.Start});
        }
        return new(raw?"CAN brut 11-bit":"UDS LIVE",lines,filtered,completed,excluded,unmatched,invalid+t.Invalid+r.Invalid,truncated,rows);
    }
}
public static class UdsCsvImportTests
{
    public static void Run(Action<bool,string> check)
    {
        string p=Path.GetTempFileName();
        try
        {
            File.WriteAllLines(p,new[]{
                "timestamp_adapter_us,can_id,id_bits,dlc,data_hex",
                "1000,0x600,11,8,0322F10000000000",
                "2000,0x580,11,8,100A62F100008510",
                "2500,0x600,11,8,3000000000000000",
                "3000,0x580,11,8,2103040506000000",
                "203000,0x600,11,8,033E000000000000", // malformed length for TesterPresent; excluded
                "210000,0x580,11,8,027E000000000000",
                "220000,0x600,11,8,0322000100000000",
                "221000,0x580,11,8,037F223100000000",
                "230000,0x601,11,8,0322F10000000000",
                "240000,0x600,11,8,0322F19000000000",
                "241000,0x580,11,8,101462F190313233",
                "242000,0x580,11,8,2234353637383930", // missing CF 1
                "500000,0x600,11,8,0322F15400000000",
                "501000,0x580,11,8,0562F15400210000"});
            var r=UdsCsvImport.Read(p,"600/580");
            check(r.Reads.Count==2&&r.Reads[0].Response=="62 F1 00 00 85 10 03 04 05 06","CSV ISO-TP and pair filtering");
            check(r.Excluded==1&&r.Unmatched>=2&&r.Invalid>0,"CSV excludes unsupported and malformed exchanges");
            check(r.Reads[0].DelayMs==497,"CSV delay after response");
            check(UdsSequenceEngine.Validate(r.Reads.Select(x=>x.ToStep()),false).Length==2,"CSV transfer validates all rows");
            File.WriteAllLines(p,new[]{"utc,cycle,step,direction,address,hex,status,elapsed_ms,label",
                "\"2026-12-07T10:00:00.0000000Z\",1,1,\"TX\",\"600/580\",\"22 F1 00\",\"\",0,\"label, comma\"",
                "\"2026-12-07T10:00:00.0500000Z\",1,1,\"RX\",\"600/580\",\"62 F1 00 00 85 10\",\"OK\",50,\"label, comma\""});
            r=UdsCsvImport.Read(p,"600/580");
            check(r.Reads.Count==1&&r.Reads[0].ResponseMs==50,"CSV UDS quoted fields");
            var auto=UdsCsvImport.Discover(p);
            check(auto.Pairs.Count==1&&auto.Reads.Count==1,"Automatic explicit UDS pair");
            File.WriteAllLines(p,new[]{"timestamp_adapter_us,can_id,id_bits,dlc,data_hex",
                "1000,0x600,11,8,0322F10000000000",
                "2000,0x580,11,8,0662F10000851000",
                "3000,0x7E0,11,8,0322F10000000000",
                "4000,0x7E8,11,8,0662F10000590700",
                "5000,0x600,11,8,0322F15400000000",
                "6000,0x580,11,8,0562F15400210000"});
            auto=UdsCsvImport.Discover(p);
            check(auto.Pairs.Count==2&&auto.Reads.Count==3,"Automatic raw physical pairs and F100");
            var steps=UdsCsvImport.ToChronologicalSteps(auto.Reads);
            check(steps.Select(x=>x.Address).SequenceEqual(new[]{"600/580","7E0/7E8","600/580"}),"Chronological multi ECU");
            check(UdsSequenceEngine.Parse(UdsSequenceEngine.Serialize(steps))[0].OriginalResponse=="62 F1 00 00 85 10","Persist original RX");
            check(UdsSequenceEngine.Compare([0x62,0xF1,0,1],new UdsResponse([0x62,0xF1,0,2],true),true).StartsWith("Diferit"),"Valid dynamic difference distinct from failure");
            check(UdsSequenceEngine.Parse("BEAR-UDS-READ/1\n600/580|22 F1 00|250|1000|62 F1 00|test").Count==1,"Legacy TXT compatible");
            File.WriteAllLines(p,new[]{"timestamp_adapter_us,can_id,id_bits,dlc,data_hex",
                "1000,0x600,11,8,0322F10000000000",
                "1100,0x601,11,8,0322F10000000000",
                "2000,0x580,11,8,0662F10000851000"});
            auto=UdsCsvImport.Discover(p);
            check(auto.Pairs.Count==0&&auto.Ambiguous>0,"Ambiguous simultaneous requests not automatically assigned");
        }
        finally{File.Delete(p);}
    }
}
