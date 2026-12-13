using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Forms;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Services;

/// <summary>
/// Task AI-P12 — file → text cho knowledge upload (.txt/.md/.csv/.docx v1).
/// Result record: Text (nội dung đọc được), Error (lý do từ chối hiển thị UI),
/// Truncated (cắt ở 20k — mirror giới hạn extract hiện có).
/// </summary>
public sealed class KnowledgeFileTextExtractorTests
{
    private readonly KnowledgeFileTextExtractor _sut = new();

    private static IBrowserFile FileOf(string name, string content)
        => new FakeBrowserFile(name, Encoding.UTF8.GetBytes(content));

    private static IBrowserFile FileOf(string name, byte[] bytes)
        => new FakeBrowserFile(name, bytes);

    private sealed class FakeBrowserFile : IBrowserFile
    {
        private readonly byte[] _bytes;
        public FakeBrowserFile(string name, byte[] bytes) { Name = name; _bytes = bytes; }
        public string Name { get; }
        public DateTimeOffset LastModified => DateTimeOffset.UnixEpoch;
        public long Size => _bytes.Length;
        public string ContentType => "application/octet-stream";
        public Stream OpenReadStream(long maxAllowedSize = 512000, CancellationToken ct = default)
            => new MemoryStream(_bytes);
    }

    private static byte[] MakeDocx(params string[] paragraphs)
    {
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            main.Document = new Document(new Body());
            foreach (var p in paragraphs)
                main.Document.Body!.Append(new Paragraph(new Run(new Text(p))));
            main.Document.Save();
        }
        return ms.ToArray();
    }

    // ---------- happy paths ----------

    [Fact]
    public async Task Txt_ReturnsContent()
    {
        var r = await _sut.ExtractTextAsync(FileOf("huong-dan.txt", "Bước 1: mở cửa\nBước 2: pha chế"));
        r.Error.Should().BeNull();
        r.Text.Should().Be("Bước 1: mở cửa\nBước 2: pha chế");
        r.Truncated.Should().BeFalse();
    }

    [Fact]
    public async Task Md_ReturnsContent()
    {
        var r = await _sut.ExtractTextAsync(FileOf("chinh-sach.md", "## Đổi trả\n- Trong 7 ngày"));
        r.Error.Should().BeNull();
        r.Text.Should().Contain("Đổi trả");
    }

    [Fact]
    public async Task Csv_ReturnsContent()
    {
        var r = await _sut.ExtractTextAsync(FileOf("cong-thuc.csv", "Mon,Nguyen lieu\nTra sua,Tra den"));
        r.Error.Should().BeNull();
        r.Text.Should().Contain("Tra sua");
    }

    [Fact]
    public async Task Txt_UppercaseExtension_StillReads()
    {
        var r = await _sut.ExtractTextAsync(FileOf("POLICY.TXT", "nội dung"));
        r.Error.Should().BeNull();
        r.Text.Should().Be("nội dung");
    }

    [Fact]
    public async Task Txt_ZeroBom_StillReadsUtf8()
    {
        var withBom = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("nội dung")).ToArray();
        var r = await _sut.ExtractTextAsync(FileOf("a.txt", withBom));
        r.Error.Should().BeNull();
        r.Text.Should().Contain("nội dung");
    }

    [Fact]
    public async Task Docx_ReturnsParagraphText()
    {
        var bytes = MakeDocx("Chính sách đổi lịch", "Báo trước 24h", "Không hoàn cọc");
        var r = await _sut.ExtractTextAsync(FileOf("chinh-sach.docx", bytes));
        r.Error.Should().BeNull();
        r.Text.Should().Contain("Chính sách đổi lịch");
        r.Text.Should().Contain("Báo trước 24h");
        r.Text.Should().Contain("Không hoàn cọc");
    }

    // ---------- reject paths ----------

    [Fact]
    public async Task Doc_Legacy_ReturnsError()
    {
        var r = await _sut.ExtractTextAsync(FileOf("cu.doc", "binary-junk"));
        r.Text.Should().BeNull();
        r.Error.Should().Contain("docx");
    }

    [Fact]
    public async Task Pdf_ReturnsError()
    {
        var r = await _sut.ExtractTextAsync(FileOf("huong-dan.pdf", "%PDF-1.4"));
        r.Text.Should().BeNull();
        r.Error.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task UnknownExtension_ReturnsError()
    {
        var r = await _sut.ExtractTextAsync(FileOf("data.bin", "junk"));
        r.Text.Should().BeNull();
        r.Error.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task EmptyFile_ReturnsError()
    {
        var r = await _sut.ExtractTextAsync(FileOf("rong.txt", ""));
        r.Text.Should().BeNull();
        r.Error.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Oversize_ReturnsError()
    {
        var big = new byte[5 * 1024 * 1024]; // 5MB > cap 4MB
        var r = await _sut.ExtractTextAsync(FileOf("to.txt", big));
        r.Text.Should().BeNull();
        r.Error.Should().Contain("4");
    }

    // ---------- truncation ----------

    [Fact]
    public async Task Over20kChars_Truncates()
    {
        var longText = new string('x', 25_000);
        var r = await _sut.ExtractTextAsync(FileOf("dai.txt", longText));
        r.Error.Should().BeNull();
        r.Truncated.Should().BeTrue();
        r.Text!.Length.Should().BeLessThanOrEqualTo(20_000);
    }
}
