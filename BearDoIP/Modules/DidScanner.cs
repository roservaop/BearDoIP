using BearDoIP.Core;
using BearDoIP.Uds;

namespace BearDoIP.Modules;

/// <summary>
/// Enumerates data identifiers on one ECU by asking for them over a range and keeping the answers.
/// Our own description source: the OEM files are encrypted, so DIDs are discovered, not read.
/// </summary>
public static class DidScanner
{
    /// <summary>One DID attempt: positive with data, or a negative worth remembering.</summary>
    public sealed record Hit(int Did, byte[] Data, int Nrc, bool Ok);

    public static List<Hit> Scan(UdsClient uds, int address, int from, int to, int timeoutMs,
        IProgress<ScanProgress> progress, CancellationToken ct, Action<string> log)
    {
        var hits = new List<Hit>();
        if (from > to) (from, to) = (to, from);
        from = Math.Max(0, from);
        to = Math.Min(0xFFFF, to);
        if (!uds.TrySelect(address, log)) return hits;

        int total = to - from + 1, done = 0;
        for (int did = from; did <= to; did++)
        {
            ct.ThrowIfCancellationRequested();
            done++;
            if (done % 16 == 0 || done == total)
                progress.Report(new ScanProgress(done * 100 / Math.Max(1, total), $"DID 0x{did:X4} pe 0x{address:X2}"));

            var r = uds.ReadDid(did, timeoutMs);
            if (r.Positive)
                hits.Add(new Hit(did, r.Raw.Length > 3 ? r.Raw[3..] : Array.Empty<byte>(), -1, true));
            else if (r.Nrc is 0x11 or 0x22 or 0x31)
                hits.Add(new Hit(did, Array.Empty<byte>(), r.Nrc, false));
        }
try
        {
            Directory.CreateDirectory(DataFiles.Recordings);
            var path = Path.Combine(DataFiles.Recordings, $"dids_{address:X2}_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
            using var w = new StreamWriter(path);
            w.WriteLine("DID,Stare,Lungime,Date");
            foreach (var h in hits)
                w.WriteLine($"0x{h.Did:X4},{(h.Ok ? "OK" : $"NRC 0x{h.Nrc:X2}")},{h.Data.Length},{Convert.ToHexString(h.Data)}");
            log("   export: " + path);
        }
        catch { }
        log($"0x{address:X2}: {hits.Count(h => h.Ok)} DID-uri cu răspuns din {total} încercate.");
        return hits;
    }
}
