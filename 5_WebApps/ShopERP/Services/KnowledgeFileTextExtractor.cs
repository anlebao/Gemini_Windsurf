using DocumentFormat.OpenXml.Packaging;
using Microsoft.AspNetCore.Components.Forms;

namespace VanAn.ShopERP.Services;

/// <summary>
/// AI-P12 — file tài liệu (.txt/.md/.csv/.docx) → plain text để đổ vào form
/// knowledge upload. Binary không rời ShopERP: text đi qua pipeline ingest
/// hiện có (approval gate G14 + sanitizer) — vanan-ai contract không đổi.
/// Fail-open: mọi lỗi → Error string hiển thị UI, không throw.
/// </summary>
public interface IKnowledgeFileTextExtractor
{
    Task<KnowledgeFileExtractResult> ExtractTextAsync(IBrowserFile file, CancellationToken ct = default);
}

public sealed record KnowledgeFileExtractResult(string? Text, string? Error, bool Truncated);

public sealed class KnowledgeFileTextExtractor : IKnowledgeFileTextExtractor
{
    private const long MaxFileBytes = 4 * 1024 * 1024; // 4MB — đủ cho policy/hướng dẫn text
    private const int MaxChars = 20_000; // mirror giới hạn _extractInput trên page

    public async Task<KnowledgeFileExtractResult> ExtractTextAsync(IBrowserFile file, CancellationToken ct = default)
    {
        if (file is null || file.Size == 0)
            return new(null, "File rỗng hoặc không đọc được.", false);
        if (file.Size > MaxFileBytes)
            return new(null, "File quá lớn — tối đa 4MB.", false);

        var ext = Path.GetExtension(file.Name)?.ToLowerInvariant();
        try
        {
            await using var raw = file.OpenReadStream(MaxFileBytes, ct);
            using var ms = new MemoryStream();
            await raw.CopyToAsync(ms, ct); // browser stream có thể non-seekable → copy trước
            ms.Position = 0;

            var text = ext switch
            {
                ".txt" or ".md" or ".csv" => await ReadTextAsync(ms, ct),
                ".docx" => ReadDocx(ms),
                ".doc" => null, // Word 97 legacy — OpenXML không đọc
                _ => null,
            };

            if (text is null && ext is ".doc")
                return new(null, "File .doc cũ không đọc được — lưu lại thành .docx rồi tải lên.", false);
            if (text is null)
                return new(null, "Định dạng không hỗ trợ — chấp nhận .txt, .md, .csv, .docx.", false);
            if (string.IsNullOrWhiteSpace(text))
                return new(null, "File không có nội dung văn bản.", false);

            text = text.Trim();
            return text.Length > MaxChars
                ? new(text[..MaxChars], null, true)
                : new(text, null, false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new(null, $"Không đọc được file ({ext ?? "không rõ định dạng"}) — thử lưu thành .txt hoặc .docx.", false);
        }
    }

    private static async Task<string> ReadTextAsync(Stream s, CancellationToken ct)
    {
        using var reader = new StreamReader(s, detectEncodingFromByteOrderMarks: true);
        return await reader.ReadToEndAsync(ct);
    }

    /// <summary>DOCX → join text các paragraph (bảng/table đọc theo paragraph —
    /// mất layout bảng, accepted v1 vì owner review textarea trước khi gửi).</summary>
    private static string ReadDocx(Stream s)
    {
        using var doc = WordprocessingDocument.Open(s, false);
        var body = doc.MainDocumentPart?.Document?.Body;
        if (body is null) return string.Empty;
        return string.Join('\n', body.Elements<DocumentFormat.OpenXml.Wordprocessing.Paragraph>()
            .Select(p => p.InnerText.Trim())
            .Where(t => t.Length > 0));
    }
}
