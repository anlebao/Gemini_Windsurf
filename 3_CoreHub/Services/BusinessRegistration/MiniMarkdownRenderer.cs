using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace VanAn.CoreHub.Services.BusinessRegistration;

/// <summary>
/// BR-3: mini markdown→HTML subset renderer (heading/bold/italic/list/table/blockquote/hr)
/// — Markdig chưa trong Directory.Packages.props, KHÔNG thêm dep (stop rule BR-3).
/// Input luôn được HTML-escape trước khi transform → chống injection từ profile data.
/// </summary>
public static partial class MiniMarkdownRenderer
{
    /// <summary>Render markdown subset → HTML fragment (đã escape input).</summary>
    public static string RenderBody(string markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return string.Empty;
        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        var sb = new StringBuilder();
        var i = 0;
        while (i < lines.Length)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line)) { i++; continue; }

            if (TableRow().IsMatch(line))
            {
                var tbl = new StringBuilder("<table>");
                var header = ParseCells(line);
                i++;
                if (i < lines.Length && TableSep().IsMatch(lines[i]))
                {
                    tbl.Append("<thead><tr>");
                    foreach (var c in header) tbl.Append($"<th>{Inline(c)}</th>");
                    tbl.Append("</tr></thead><tbody>");
                    i++;
                }
                else tbl.Append("<tbody>");
                while (i < lines.Length && TableRow().IsMatch(lines[i]))
                {
                    tbl.Append("<tr>");
                    foreach (var c in ParseCells(lines[i])) tbl.Append($"<td>{Inline(c)}</td>");
                    tbl.Append("</tr>");
                    i++;
                }
                sb.Append(tbl).Append("</tbody></table>");
                continue;
            }
            if (line.StartsWith("### ")) { sb.Append($"<h3>{Inline(line[4..])}</h3>"); i++; continue; }
            if (line.StartsWith("## ")) { sb.Append($"<h2>{Inline(line[3..])}</h2>"); i++; continue; }
            if (line.StartsWith("# ")) { sb.Append($"<h1>{Inline(line[2..])}</h1>"); i++; continue; }
            if (line.StartsWith("> "))
            {
                var q = new StringBuilder("<blockquote>");
                while (i < lines.Length && lines[i].StartsWith("> "))
                { q.Append($"<p>{Inline(lines[i][2..])}</p>"); i++; }
                sb.Append(q).Append("</blockquote>");
                continue;
            }
            if (line.TrimStart().StartsWith("- ") || line.TrimStart().StartsWith("* "))
            {
                var ul = new StringBuilder("<ul>");
                while (i < lines.Length && (lines[i].TrimStart().StartsWith("- ") || lines[i].TrimStart().StartsWith("* ")))
                {
                    var item = lines[i].TrimStart()[2..];
                    var checkbox = item.StartsWith("[ ]") || item.StartsWith("[x]");
                    if (checkbox) item = "☐" + item[3..];
                    ul.Append($"<li>{Inline(item)}</li>");
                    i++;
                }
                sb.Append(ul).Append("</ul>");
                continue;
            }
            if (OrderedItem().IsMatch(line))
            {
                var ol = new StringBuilder("<ol>");
                while (i < lines.Length && OrderedItem().IsMatch(lines[i]))
                { ol.Append($"<li>{Inline(OrderedItem().Replace(lines[i], ""))}</li>"); i++; }
                sb.Append(ol).Append("</ol>");
                continue;
            }
            if (line.Trim() is "---" or "***") { sb.Append("<hr/>"); i++; continue; }

            var para = new StringBuilder();
            while (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i])
                && !TableRow().IsMatch(lines[i]) && !lines[i].StartsWith('#')
                && !lines[i].StartsWith("> ") && !lines[i].TrimStart().StartsWith("- ")
                && !OrderedItem().IsMatch(lines[i]) && lines[i].Trim() is not ("---" or "***"))
            { para.Append(lines[i]).Append(' '); i++; }
            sb.Append($"<p>{Inline(para.ToString().TrimEnd())}</p>");
        }
        return sb.ToString();
    }

    /// <summary>Trang in A4 hoàn chỉnh — watermark overlay khi mẫu chưa review pháp chế.</summary>
    public static string RenderPrintPage(string title, string bodyMarkdown, string? watermark = null)
    {
        var t = WebUtility.HtmlEncode(title);
        var wm = watermark == null ? "" :
            $"""<div class="watermark">{WebUtility.HtmlEncode(watermark)}</div>""";
        return $$"""
        <!doctype html>
        <html lang="vi"><head><meta charset="utf-8"/>
        <title>{{t}}</title>
        <style>
          @page { size: A4; margin: 20mm 18mm; }
          body { font-family: "Times New Roman", serif; font-size: 13pt; line-height: 1.5; color: #111; max-width: 174mm; margin: auto; }
          h1 { font-size: 16pt; text-align: center; text-transform: uppercase; }
          h2 { font-size: 13.5pt; margin-top: 1.2em; } h3 { font-size: 13pt; }
          table { border-collapse: collapse; width: 100%; margin: 8pt 0; }
          th, td { border: 1px solid #444; padding: 4pt 6pt; font-size: 12pt; vertical-align: top; }
          th { background: #f0f0f0; }
          blockquote { border-left: 3px solid #999; margin: 8pt 0; padding: 2pt 10pt; color: #555; font-style: italic; }
          .watermark { position: fixed; top: 45%; left: 8%; transform: rotate(-30deg);
            font-size: 42pt; color: rgba(200,0,0,.18); font-weight: bold; pointer-events: none;
            z-index: 1000; white-space: nowrap; }
          @media print { .watermark { position: fixed; } }
        </style></head><body>
        {{wm}}
        {{RenderBody(bodyMarkdown)}}
        </body></html>
        """;
    }

    private static string[] ParseCells(string line)
        => line.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray();

    /// <summary>Inline: escape → **bold** → *italic* → `code`.</summary>
    private static string Inline(string text)
    {
        var s = WebUtility.HtmlEncode(text);
        s = BoldRegex().Replace(s, "<strong>$1</strong>");
        s = ItalicRegex().Replace(s, "<em>$1</em>");
        s = CodeRegex().Replace(s, "<code>$1</code>");
        return s;
    }

    [GeneratedRegex(@"^\s*\|.*\|\s*$")] private static partial Regex TableRow();
    [GeneratedRegex(@"^\s*\|[\s\-:|]+\|\s*$")] private static partial Regex TableSep();
    [GeneratedRegex(@"^\s*\d+\.\s+")] private static partial Regex OrderedItem();
    [GeneratedRegex(@"\*\*([^*]+)\*\*")] private static partial Regex BoldRegex();
    [GeneratedRegex(@"\*([^*]+)\*")] private static partial Regex ItalicRegex();
    [GeneratedRegex(@"`([^`]+)`")] private static partial Regex CodeRegex();
}
