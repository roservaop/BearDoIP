using System.Text.RegularExpressions;
using BearDoIP.Core;
using BearDoIP.Uds;

namespace BearDoIP.Modules;

/// <summary>O linie de lot: cerere UDS sau cadru CAN brut.</summary>
public sealed record CanLine(bool Raw, int Id, byte[] Data, int DelayMs, string Text, string? Error);

/// <summary>Parser și expeditor pentru loturi (fișier CSV/TXT sau text lipit).</summary>
public static class CanFrames
{
    private static readonly Regex IdRx = new("^0x([0-9A-Fa-f]{1,8})$", RegexOptions.Compiled);
    private static readonly Regex DelayRx = new(@"^\+(\d+)$", RegexOptions.Compiled);
    private static readonly Regex HexByte = new("^[0-9A-Fa-f]{1,2}$", RegexOptions.Compiled);

    public static List<CanLine> Parse(string text)
    {
        var list = new List<CanLine>();
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim().TrimEnd('\r');
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';') || line.StartsWith("//")) continue;
            var bar = line.LastIndexOf("x|", StringComparison.Ordinal);
            if (bar >= 0) line = line[(bar + 2)..].Trim();
            var tok = line.Split(new[] { ' ', ',', ';', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            int delay = 0, i = 0;
            if (tok.Length > 0 && DelayRx.Match(tok[0]) is { Success: true } dm)
            { delay = int.Parse(dm.Groups[1].Value); i = 1; }
            if (i >= tok.Length) { list.Add(new CanLine(false, 0, [], delay, line, "linie fără date")); continue; }

            var m = IdRx.Match(tok[i]);
            if (m.Success)
            {
                var id = Convert.ToInt32(m.Groups[1].Value, 16);
                var data = new List<byte>();
                string? err = null;
                for (int k = i + 1; k < tok.Length; k++)
                {
                    if (!HexByte.IsMatch(tok[k])) { err = $"„{tok[k]}” nu e octet hex"; break; }
                    data.Add(Convert.ToByte(tok[k], 16));
                }
                if (err == null && data.Count == 0) err = "cadru fără date";
                if (err == null && data.Count > 8) err = "peste 8 octeți";
                list.Add(new CanLine(true, id, data.ToArray(), delay, line, err));
            }
            else
            {
                try { list.Add(new CanLine(false, 0, HexUtil.Parse(string.Join(' ', tok[i..])), delay, line, null)); }
                catch (FormatException ex) { list.Add(new CanLine(false, 0, [], delay, line, ex.Message)); }
            }
        }
        return list;
    }

    public static async Task<(int Sent, int Failed)> SendAsync(DiagSession s, IReadOnlyList<CanLine> lines,
        int ecu, int defaultDelay, Action<string> log, CancellationToken ct)
    {
        return await s.RunAsync(u =>
        {
            u.Select(ecu);
            int sent = 0, failed = 0;
            foreach (var l in lines)
            {
                ct.ThrowIfCancellationRequested();
                if (l.Error != null) { log($"✗ {l.Text} — {l.Error}"); failed++; continue; }
                var wait = l.DelayMs > 0 ? l.DelayMs : defaultDelay;
                if (wait > 0) ct.WaitHandle.WaitOne(wait);
                if (l.Raw)
                {
                    if (u.SendRawFrame(l.Id, l.Data)) { log($"→ 0x{l.Id:X3} {HexUtil.Of(l.Data)}"); sent++; }
                    else { log($"✗ 0x{l.Id:X3} — {u.LastRawError}"); failed++; }
                }
                else
                {
                    var r = u.Send(l.Data);
                    log($"→ {HexUtil.Of(l.Data)}   ← {(r.NoResponse ? "fără răspuns" : r.ToHex())}");
                    if (r.Positive) sent++; else failed++;
                }
            }
            return (sent, failed);
        }, ct);
    }
}
