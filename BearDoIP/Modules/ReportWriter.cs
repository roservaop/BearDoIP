using System.Globalization;
using System.Net;
using System.Text;
using BearDoIP.Core;

namespace BearDoIP.Modules;

public sealed record ReportMeta(string Client, string Plate, string Km, string Technician, string Notes);

/// <summary>Customer report as a self-contained HTML page (open in browser → Ctrl+P → Save as PDF) + CSV.</summary>
public static class ReportWriter
{
    private static string H(string? s) => WebUtility.HtmlEncode(s ?? "");

    public static string Html(DiagContext ctx, ReportMeta m)
    {
        var sb = new StringBuilder();
        sb.Append("""
            <!DOCTYPE html><html lang="ro"><head><meta charset="utf-8"><title>Raport diagnoză</title>
            <style>
            body{font-family:Segoe UI,Arial,sans-serif;color:#1b1f24;margin:32px;font-size:13px}
            h1{font-size:22px;margin:0}h2{font-size:15px;margin:26px 0 8px;border-bottom:2px solid #1b1f24;padding-bottom:4px}
            .muted{color:#667}.grid{display:grid;grid-template-columns:160px 1fr;gap:4px 16px;margin-top:14px}
            table{border-collapse:collapse;width:100%}th,td{text-align:left;padding:6px 8px;border-bottom:1px solid #dde}
            th{background:#f1f3f6;font-weight:600}.act{color:#c0262d;font-weight:600}.ok{color:#2a7a2a}
            .foot{margin-top:40px;display:flex;justify-content:space-between}.sig{border-top:1px solid #999;width:220px;padding-top:4px;text-align:center}
            @media print{body{margin:12mm}}
            </style></head><body>
            """);
        sb.Append("<h1>Raport de diagnoză</h1>");
        sb.Append($"<div class=\"muted\">Generat cu Bear DoIP · {DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture)}</div>");

        sb.Append("<div class=\"grid\">");
        Row(sb, "VIN", string.IsNullOrEmpty(ctx.Vin) ? "necunoscut" : ctx.Vin);
        Row(sb, "Profil vehicul", ctx.Profile.Name);
        Row(sb, "Nr. înmatriculare", m.Plate);
        Row(sb, "Kilometraj", m.Km);
        Row(sb, "Client", m.Client);
        Row(sb, "Tehnician", m.Technician);
        Row(sb, "Adaptor", ctx.Session?.Transport.Name ?? "—");
        sb.Append("</div>");

        sb.Append($"<h2>Calculatoare ({ctx.Ecus.Count})</h2>");
        if (ctx.Ecus.Count == 0) sb.Append("<p class=\"muted\">Nu a fost efectuată scanarea calculatoarelor.</p>");
        else
        {
            sb.Append("<table><tr><th>Adresă</th><th>Calculator</th><th>Coduri</th><th>Stare</th></tr>");
            foreach (var e in ctx.Ecus)
            {
                var cls = e.DtcCount > 0 ? "act" : e.DtcCount == 0 ? "ok" : "";
                sb.Append($"<tr><td>{H(e.AddressText)}</td><td>{H(e.Name)}</td><td class=\"{cls}\">{H(e.DtcText)}</td><td>{H(e.State)}</td></tr>");
            }
            sb.Append("</table>");
        }

        sb.Append($"<h2>Coduri de eroare ({ctx.Dtcs.Count})</h2>");
        if (ctx.Dtcs.Count == 0) sb.Append($"<p>0 coduri afișate. Calculatoare cu rezultat de citire: {ctx.Ecus.Count(e => e.DtcCount.HasValue)}/{ctx.Ecus.Count}.</p>");
        else
        {
            sb.Append("<table><tr><th>Calculator</th><th>Cod</th><th>Descriere</th><th>Tip defect</th><th>Stare</th></tr>");
            foreach (var d in ctx.Dtcs)
            {
                var code = string.IsNullOrEmpty(d.Ftb) ? d.Code : $"{d.Code}-{d.Ftb}";
                var cls = d.StateText.StartsWith("Activ") ? "act" : "";
                sb.Append($"<tr><td>{H(d.EcuText)}</td><td><b>{H(code)}</b></td><td>{H(d.Description)}</td><td>{H(d.FtbText)}</td><td class=\"{cls}\">{H(d.StateText)}</td></tr>");
            }
            sb.Append("</table>");
        }

        if (!string.IsNullOrWhiteSpace(m.Notes))
            sb.Append($"<h2>Observații</h2><p>{H(m.Notes).Replace("\n", "<br>")}</p>");

        sb.Append("<div class=\"foot\"><div class=\"sig\">Tehnician</div><div class=\"sig\">Client</div></div>");
        sb.Append("</body></html>");
        return sb.ToString();
    }

    private static void Row(StringBuilder sb, string k, string v) =>
        sb.Append($"<div class=\"muted\">{H(k)}</div><div>{H(string.IsNullOrWhiteSpace(v) ? "—" : v)}</div>");

    public static string DtcCsv(DiagContext ctx)
    {
        var sep = CultureInfo.CurrentCulture.TextInfo.ListSeparator;
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(sep, "VIN", "Calculator", "Cod", "Tip defect", "Descriere", "Stare", "Status"));
        foreach (var d in ctx.Dtcs)
            sb.AppendLine(string.Join(sep, Csv(ctx.Vin), Csv(d.EcuText), Csv(d.Code + (d.Ftb == "" ? "" : "-" + d.Ftb)),
                Csv(d.FtbText), Csv(d.Description), Csv(d.StateText), Csv(d.StatusHex)));
        return sb.ToString();
    }

    public static string Csv(string s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";

    public static string SafeName(string s)
    {
        var bad = Path.GetInvalidFileNameChars();
        var t = new string((s ?? "").Where(c => !bad.Contains(c)).ToArray()).Trim();
        return t.Length == 0 ? "vehicul" : t;
    }
}
