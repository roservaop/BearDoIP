namespace BearDoIP.Modules;

// Offline service labels only; never generates or exports a diagnostic request.
public sealed record OeEvent(double TimeMs,string Direction,string Service,string Outcome);
public static class OeEventSummary
{
    public static List<OeEvent> Read(CanCsvData data,string tx,string rx)
    {
        if(string.Equals(tx,rx,StringComparison.OrdinalIgnoreCase))throw new FormatException("TX și RX trebuie să fie diferite.");
        var ids=CanCsvViewerData.Filter(data,tx+","+rx,11);
        string Normalize(string s)=>uint.Parse(s.Trim().StartsWith("0x",StringComparison.OrdinalIgnoreCase)?s.Trim()[2..]:s.Trim(),System.Globalization.NumberStyles.HexNumber).ToString("X3");
        tx=Normalize(tx);rx=Normalize(rx);
        var list=new List<OeEvent>();
        foreach(var f in ids)
        {
            if(f.CanId!=tx&&f.CanId!=rx)continue;
            var b=Convert.FromHexString(f.DataHex);
            if(b.Length<2||b[0]>>4!=0||(b[0]&15)<1||(b[0]&15)>b.Length-1)continue;
            int n=b[0]&15;int sid=b[1];bool request=f.CanId==tx;
            if(request)
            {
                if(sid is not (0x10 or 0x11 or 0x14 or 0x19 or 0x22 or 0x27 or 0x2E or 0x2F or 0x31 or 0x3E))continue;
                list.Add(new(f.RelativeMs,"TX",Label(sid),"Cerere observată"));
            }
            else if(sid==0x7F&&n==3)
                list.Add(new(f.RelativeMs,"RX",Label(b[2]),b[3]==0x78?"În procesare":"NRC "+b[3].ToString("X2")));
            else if(sid is 0x50 or 0x51 or 0x54 or 0x59 or 0x62 or 0x67 or 0x6E or 0x6F or 0x71 or 0x7E)
                list.Add(new(f.RelativeMs,"RX",Label(sid-0x40),"Răspuns pozitiv observat"));
        }
        return list;
    }
    private static string Label(int sid)=>sid switch
    {
        0x10=>"10 – Sesiune",0x11=>"11 – Reset ECU",0x14=>"14 – Ștergere DTC",0x19=>"19 – Citire DTC",
        0x22=>"22 – Citire DID",0x27=>"27 – Autorizare",0x2E=>"2E – Scriere DID",0x2F=>"2F – Acționare",
        0x31=>"31 – Rutină",0x3E=>"3E – TesterPresent",_=>sid.ToString("X2")
    };
}
public static class OeEventTests
{
    public static void Run(Action<bool,string> check)
    {
        var data=new CanCsvData(new(){new(1,1000,0,"600",11,3,"022200"),new(2,2000,1,"580",11,4,"037F2278"),new(3,3000,2,"580",11,5,"0462000001"),new(4,4000,3,"601",11,3,"023E00")},0,4,"test");
        var r=OeEventSummary.Read(data,"600","580");
        check(r.Count==3&&r[1].Outcome=="În procesare"&&r[2].Outcome=="Răspuns pozitiv observat","OE event labels, explicit pair, passive");
    }
}
