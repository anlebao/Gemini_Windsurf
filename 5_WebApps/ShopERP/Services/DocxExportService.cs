using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace VanAn.ShopERP.Services;

/// <summary>
/// B4: markdown → docx. Hỗ trợ: `#/##/###` heading, `- ` bullet, `**bold**` inline,
/// `---` → bỏ, `*italic*` (footer mẫu tham khảo). Mọi output có footer trang
/// "Mẫu tham khảo — Vạn An Cooperative OS" theo DoD B4.
/// </summary>
public static partial class DocxExportService
{
    public static byte[] MarkdownToDocx(string markdown, string title)
    {
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            main.Document = new Document(new Body());

            foreach (var raw in markdown.Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                if (string.IsNullOrWhiteSpace(line) || line.Trim() == "---") continue;

                var (text, level, bullet) = Classify(line);
                var p = new Paragraph();
                if (level > 0)
                    p.Append(new ParagraphProperties(
                        new ParagraphStyleId { Val = $"Heading{level}" },
                        new SpacingBetweenLines { Before = "160", After = "80" }));
                else if (bullet)
                {
                    p.Append(new ParagraphProperties(new Indentation { Left = "360" }));
                    text = "• " + text;
                }
                AppendRuns(p, text);
                main.Document.Body!.Append(p);
            }

            var sect = new SectionProperties();
            var footerPart = main.AddNewPart<FooterPart>();
            footerPart.Footer = new Footer(new Paragraph(
                new ParagraphProperties(new Justification { Val = JustificationValues.Center }),
                new Run(new RunProperties(
                    new RunFonts { Ascii = "Times New Roman", HighAnsi = "Times New Roman" },
                    new FontSize { Val = "18" }, new Italic()),
                    new Text("Mẫu tham khảo — Vạn An Cooperative OS"))));
            sect.Append(new FooterReference { Type = HeaderFooterValues.Default, Id = main.GetIdOfPart(footerPart) });
            main.Document.Body.Append(sect);
            main.Document.Save();
        }
        return ms.ToArray();
    }

    private static (string text, int level, bool bullet) Classify(string line)
    {
        var m = Regex.Match(line, @"^(#{1,3})\s+(.*)$");
        if (m.Success) return (m.Groups[2].Value, m.Groups[1].Length, false);
        var t = line.TrimStart();
        return t.StartsWith("- ") ? (t[2..], 0, true) : (t, 0, false);
    }

    /// <summary>Inline: **bold** → bold run; *italic* → italic run; còn lại plain.</summary>
    private static void AppendRuns(Paragraph p, string text)
    {
        // Regex groups: 1 = bold content (**…**), 2 = italic content (*…*), 3 = plain text.
        // (Bug cũ: lấy content từ Groups[4] — group không tồn tại → mọi run rỗng → docx trống.)
        foreach (Match m in InlineRegex().Matches(text))
        {
            var isBold = m.Groups[1].Success;
            var isItalic = !isBold && m.Groups[2].Success;
            var content = isBold ? m.Groups[1].Value
                : isItalic ? m.Groups[2].Value
                : m.Groups[3].Success ? m.Groups[3].Value : m.Value;
            if (content.Length == 0) continue;

            var rp = new RunProperties(new RunFonts { Ascii = "Times New Roman", HighAnsi = "Times New Roman" });
            if (isBold) rp.Append(new Bold());
            if (isItalic) rp.Append(new Italic());
            p.Append(new Run(rp, new Text(content) { Space = SpaceProcessingModeValues.Preserve }));
        }
    }

    [GeneratedRegex(@"\*\*([^*]+)\*\*|\*([^*]+)\*|([^*]+)")]
    private static partial Regex InlineRegex();
}
