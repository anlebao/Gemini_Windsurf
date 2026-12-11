using System.Net.Http.Json;

namespace VanAn.KhachLink.Services.Http;

/// <summary>
/// DV-1 (2026-12-10): HTTP client cho Customer Document Vault (Gateway /api/v1/identity-docs).
/// Giấy tờ gắn NGƯỜI (X-Customer-Token → Vạn An Network ID) — tái sử dụng cross-flow:
/// upload 1 lần, các luồng sau attach bằng vaultDocumentId, không cần upload lại.
/// Dedup phía server theo SHA-256 — client gửi hash khi có.
/// </summary>
public class IdentityDocsHttpService(IHttpClientFactory httpClientFactory, ILogger<IdentityDocsHttpService> logger)
{
    private readonly HttpClient _httpClient = httpClientFactory.CreateClient("gateway");
    private readonly ILogger<IdentityDocsHttpService> _logger = logger;

    /// <summary>GET /api/v1/identity-docs/my — giấy tờ của tôi (picker "Giấy tờ đã lưu").</summary>
    public async Task<List<IdentityDocDto>> ListMyDocsAsync(string customerToken, CancellationToken ct = default)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "api/v1/identity-docs/my");
            request.Headers.Add("X-Customer-Token", customerToken);
            var resp = await _httpClient.SendAsync(request, ct);
            if (!resp.IsSuccessStatusCode) return new List<IdentityDocDto>();
            return await resp.Content.ReadFromJsonAsync<List<IdentityDocDto>>(cancellationToken: ct)
                ?? new List<IdentityDocDto>();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "ListMyDocs failed");
            return new List<IdentityDocDto>();
        }
    }

    /// <summary>POST /api/v1/identity-docs — đưa file đã upload (R2 key) vào vault. Dedup → trả entry cũ.</summary>
    public async Task<(Guid? DocumentId, string? Error)> AttachToVaultAsync(
        string customerToken,
        string docType,
        string r2Key,
        string? sha256 = null,
        string sourceFlow = "manual",
        Guid? sourceRefId = null,
        string? consentVersion = null,
        string? fileName = null,
        string? contentType = null,
        long? fileSizeBytes = null,
        CancellationToken ct = default)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/identity-docs");
            request.Headers.Add("X-Customer-Token", customerToken);
            request.Content = JsonContent.Create(new
            {
                DocType = docType,
                R2Key = r2Key,
                Sha256 = sha256,
                SourceFlow = sourceFlow,
                SourceRefId = sourceRefId,
                ConsentVersion = consentVersion,
                FileName = fileName,
                ContentType = contentType,
                FileSizeBytes = fileSizeBytes
            });
            var resp = await _httpClient.SendAsync(request, ct);
            if (!resp.IsSuccessStatusCode)
            {
                _logger.LogWarning("AttachToVault failed: {Status}", resp.StatusCode);
                return (null, $"Lưu giấy tờ thất bại (HTTP {(int)resp.StatusCode}).");
            }
            var body = await resp.Content.ReadFromJsonAsync<AttachResultBody>(cancellationToken: ct);
            return (body?.DocumentId, null);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "AttachToVault exception");
            return (null, "Lỗi kết nối khi lưu giấy tờ.");
        }
    }

    /// <summary>DELETE /api/v1/identity-docs/{id} — chủ sở hữu xóa giấy tờ khỏi vault.</summary>
    public async Task<(bool Success, string? Error)> DeleteDocAsync(
        string customerToken, Guid documentId, CancellationToken ct = default)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Delete, $"api/v1/identity-docs/{documentId}");
            request.Headers.Add("X-Customer-Token", customerToken);
            var resp = await _httpClient.SendAsync(request, ct);
            if (resp.IsSuccessStatusCode) return (true, null);
            _logger.LogWarning("DeleteDoc failed: {Status} for {DocId}", resp.StatusCode, documentId);
            return (false, resp.StatusCode == System.Net.HttpStatusCode.Forbidden
                ? "Không có quyền xóa giấy tờ này."
                : $"Xóa thất bại (HTTP {(int)resp.StatusCode}).");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "DeleteDoc exception");
            return (false, "Lỗi kết nối khi xóa giấy tờ.");
        }
    }

    /// <summary>POST /api/v1/identity-docs/{id}/replace — thay thế bằng file mới (key đã upload).</summary>
    public async Task<(Guid? DocumentId, string? Error)> ReplaceDocAsync(
        string customerToken,
        Guid documentId,
        string docType,
        string r2Key,
        string? sha256 = null,
        string sourceFlow = "manual",
        string? consentVersion = null,
        string? fileName = null,
        string? contentType = null,
        long? fileSizeBytes = null,
        CancellationToken ct = default)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, $"api/v1/identity-docs/{documentId}/replace");
            request.Headers.Add("X-Customer-Token", customerToken);
            request.Content = JsonContent.Create(new
            {
                DocType = docType,
                R2Key = r2Key,
                Sha256 = sha256,
                SourceFlow = sourceFlow,
                ConsentVersion = consentVersion,
                FileName = fileName,
                ContentType = contentType,
                FileSizeBytes = fileSizeBytes
            });
            var resp = await _httpClient.SendAsync(request, ct);
            if (!resp.IsSuccessStatusCode)
            {
                _logger.LogWarning("ReplaceDoc failed: {Status} for {DocId}", resp.StatusCode, documentId);
                return (null, $"Thay thế thất bại (HTTP {(int)resp.StatusCode}).");
            }
            var body = await resp.Content.ReadFromJsonAsync<AttachResultBody>(cancellationToken: ct);
            return (body?.DocumentId, null);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ReplaceDoc exception");
            return (null, "Lỗi kết nối khi thay thế giấy tờ.");
        }
    }

    private sealed record AttachResultBody(Guid DocumentId, bool Deduplicated);
}

/// <summary>Vault doc DTO — mirrors Gateway IdentityDocumentDto (camelCase).</summary>
public sealed record IdentityDocDto(
    Guid Id,
    Guid CustomerId,
    string DocType,
    string Status,
    string R2Key,
    string? Url,
    string? Sha256,
    string SourceFlow,
    Guid? SourceRefId,
    string? ReviewNote,
    DateTime? VerifiedAt,
    string? FileName,
    DateTime CreatedAt);
