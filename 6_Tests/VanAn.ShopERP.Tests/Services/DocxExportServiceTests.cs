using DocumentFormat.OpenXml.Packaging;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Services;

/// <summary>
/// Regression — demo bug 2026-12-23: .docx tải về mở ra trống hoàn toàn.
/// Root cause: AppendRuns lấy content từ m.Groups[4] — group KHÔNG TỒN TẠI trong
/// regex `\*\*([^*]+)\*\*|\*([^*]+)\*|([^*]+)` (chỉ 3 groups: 1=bold, 2=italic, 3=plain)
/// → mọi run text = "" → document.xml chỉ có paragraph rỗng.
/// </summary>
public class DocxExportServiceTests
{
    private static string ExtractDocumentText(byte[] docxBytes)
    {
        using var ms = new MemoryStream(docxBytes);
        using var doc = WordprocessingDocument.Open(ms, false);
        return doc.MainDocumentPart?.Document?.Body?.InnerText ?? string.Empty;
    }

    [Fact]
    public void PlainText_LineContent_PreservedInDocx()
    {
        var bytes = DocxExportService.MarkdownToDocx("Điều 1. Tên, trụ sở\nCông ty TNHH ABC", "test");
        var text = ExtractDocumentText(bytes);

        Assert.Contains("Điều 1. Tên, trụ sở", text);
        Assert.Contains("Công ty TNHH ABC", text);
    }

    [Fact]
    public void BoldSegment_ContentPreserved()
    {
        var bytes = DocxExportService.MarkdownToDocx("> **DRAFT — CHƯA REVIEW** — bản tham khảo", "test");
        var text = ExtractDocumentText(bytes);

        Assert.Contains("DRAFT — CHƯA REVIEW", text);
        Assert.Contains("bản tham khảo", text);
    }

    [Fact]
    public void ItalicSegment_ContentPreserved()
    {
        var bytes = DocxExportService.MarkdownToDocx("ghi chú *chữ nghiêng* cuối câu", "test");
        var text = ExtractDocumentText(bytes);

        Assert.Contains("chữ nghiêng", text);
        Assert.Contains("ghi chú", text);
    }

    [Fact]
    public void RealWorldHtxTemplate_ContentPreserved()
    {
        // Markdown thật từ demo (ĐIỀU LỆ HTX render 2026-12-23) — trước fix: docx trống.
        var md = "> **DRAFT — CHƯA REVIEW PHÁP CHẾ** — bản tham khảo tự động sinh.\n" +
                 "# ĐIỀU LỆ — HỢP TÁC XÃ RV HTX Probe\r\n\r\n" +
                 "## Điều 1. Tên, trụ sở\r\nRV HTX Probe — 12 Nguyễn Thị Dưỡng\r\n\r\n" +
                 "## Điều 3. Thành viên\r\nThành viên tối thiểu 05 người.";

        var bytes = DocxExportService.MarkdownToDocx(md, "ĐIỀU LỆ");
        var text = ExtractDocumentText(bytes);

        Assert.Contains("RV HTX Probe", text);
        Assert.Contains("12 Nguyễn Thị Dưỡng", text);
        Assert.Contains("Thành viên tối thiểu 05 người", text);
    }

    [Fact]
    public void Footer_AlwaysPresent()
    {
        var bytes = DocxExportService.MarkdownToDocx("nội dung", "test");
        using var ms = new MemoryStream(bytes);
        using var doc = WordprocessingDocument.Open(ms, false);
        var footer = doc.MainDocumentPart?.FooterParts.FirstOrDefault();

        Assert.NotNull(footer);
    }

    [Fact]
    public void PipeTable_RendersAsRealWordTable()
    {
        // BR-12: biểu mẫu chính thức dùng bảng (DS thành viên, ngành nghề, checkbox).
        var md = "Trước bảng\n\n| STT | Họ và tên | Vốn góp |\n|---|---|---|\n| 1 | Nguyễn Văn A | 100.000.000 |\n| 2 | Trần Thị B | 50.000.000 |\n\nSau bảng";

        var bytes = DocxExportService.MarkdownToDocx(md, "test");
        using var ms = new MemoryStream(bytes);
        using var doc = WordprocessingDocument.Open(ms, false);
        var tables = doc.MainDocumentPart?.Document?.Body?.Descendants<DocumentFormat.OpenXml.Wordprocessing.Table>().ToList();

        Assert.NotNull(tables);
        Assert.Single(tables);
        var text = tables[0].InnerText;
        Assert.Contains("Nguyễn Văn A", text);
        Assert.Contains("100.000.000", text);
        Assert.Contains("Trần Thị B", text);
    }

    [Fact]
    public void PipeTable_TextAroundTable_Preserved()
    {
        var md = "Điều 1. Mở đầu\n\n| A | B |\n|---|---|\n| x | y |\n\nĐiều 2. Kết thúc";
        var bytes = DocxExportService.MarkdownToDocx(md, "test");
        var text = ExtractDocumentText(bytes);

        Assert.Contains("Điều 1. Mở đầu", text);
        Assert.Contains("Điều 2. Kết thúc", text);
    }
}
