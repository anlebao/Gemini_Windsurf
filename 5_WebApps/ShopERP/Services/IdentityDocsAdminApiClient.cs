using System.Net.Http.Json;
using Microsoft.AspNetCore.Components.Authorization;
using VanAn.CoreHub.Services;

namespace VanAn.ShopERP.Services;

/// <summary>
/// DV-1 (2026-12-12): ShopERP client cho /api/v1/admin/identity-docs/* (SystemAdmin JWT) —
/// review queue Customer Document Vault: xác minh / từ chối giấy tờ khách đã upload.
/// Giấy tờ Verified → badge "đã xác minh" cho officer + ưu tiên reuse cross-flow.
/// </summary>
public sealed class IdentityDocsAdminApiClient : GatewayAdminApiClientBase
{
    public IdentityDocsAdminApiClient(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        IJwtTokenService jwtTokenService,
        AuthenticationStateProvider authStateProvider,
        ILogger<IdentityDocsAdminApiClient> logger)
        : base(httpClientFactory, configuration, jwtTokenService, authStateProvider, logger) { }

    protected override string GatewayRole => "SystemAdmin";

    /// <summary>Review queue — filter customerId/status optional (Pending|Verified|Rejected|Superseded).</summary>
    public async Task<List<IdentityDocAdminApiDto>> ListForReviewAsync(
        Guid? customerId = null, string? status = null, CancellationToken ct = default)
    {
        var uri = "api/v1/admin/identity-docs";
        var qs = new List<string>();
        if (customerId is not null) qs.Add($"customerId={customerId}");
        if (!string.IsNullOrWhiteSpace(status)) qs.Add($"status={Uri.EscapeDataString(status)}");
        if (qs.Count > 0) uri += "?" + string.Join("&", qs);

        var req = await CreateRequestAsync(HttpMethod.Get, uri);
        return await SendAndReadAsync<List<IdentityDocAdminApiDto>>(HttpClient, req, ct) ?? new();
    }

    /// <summary>Xác minh giấy tờ — Verified → tái dùng không cần review lại. 204 khi thành công.</summary>
    public async Task VerifyAsync(Guid documentId, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, $"api/v1/admin/identity-docs/{documentId}/verify");
        var res = await HttpClient.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode)
        {
            var body = await res.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException(
                $"Verify {documentId} failed ({(int)res.StatusCode}): {body}");
        }
    }

    /// <summary>Từ chối giấy tờ — reason bắt buộc (audit trail). Rejected → IsUsable()=false.</summary>
    public async Task RejectAsync(Guid documentId, string reason, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post,
            $"api/v1/admin/identity-docs/{documentId}/reject",
            body: new { reason });
        var res = await HttpClient.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode)
        {
            var body = await res.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException(
                $"Reject {documentId} failed ({(int)res.StatusCode}): {body}");
        }
    }
}

/// <summary>Mirror Gateway IdentityDocumentDto (camelCase JSON).</summary>
public sealed record IdentityDocAdminApiDto(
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
