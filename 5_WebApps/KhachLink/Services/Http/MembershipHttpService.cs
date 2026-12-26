using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VanAn.KhachLink.Services.Http;

/// <summary>
/// Membership Infrastructure (2026-09-29): HTTP client cho Gateway membership endpoints.
/// - Tạo hồ sơ xin gia nhập HTX (cần X-Customer-Token — applicant = Vạn An Network ID).
/// - Ghi nhận consent (Điều lệ version) — evidence.
/// - Nộp hồ sơ (Draft → Submitted).
/// - Xem Điều lệ/version của HTX (public — không cần token).
/// </summary>
public class MembershipHttpService(IHttpClientFactory httpClientFactory, ILogger<MembershipHttpService> logger)
{
    private readonly HttpClient _httpClient = httpClientFactory.CreateClient("gateway");
    private readonly ILogger<MembershipHttpService> _logger = logger;

    /// <summary>GET /api/membership/htx-profile/{htxTenantId} — Điều lệ + version (public).</summary>
    public async Task<HtxProfileDto?> GetHtxProfileAsync(Guid htxTenantId, CancellationToken ct = default)
    {
        try
        {
            var profile = await _httpClient.GetFromJsonAsync<HtxProfileDto>(
                $"api/membership/htx-profile/{htxTenantId}", cancellationToken: ct);
            return profile;
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "GetHtxProfile failed for HTX {HtxId}", htxTenantId);
            return null;
        }
    }

    /// <summary>
    /// POST /api/membership/applications — tạo hồ sơ Draft (applicant từ token, IDOR-safe).
    /// POST /api/membership/consent — ghi nhận consent Điều lệ (evidence, append-only).
    /// Trả về (applicationId, error).
    /// </summary>
    public async Task<(Guid? ApplicationId, string? Error)> CreateApplicationAndConsentAsync(
        string customerToken,
        CreateMembershipApplicationRequestDto request,
        string charterVersion,
        CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(customerToken))
            return (null, "Bạn cần đăng nhập trước khi đăng ký thành viên.");

        try
        {
            // 1. Consent Điều lệ trước (evidence — applicant phải xem Điều lệ TRƯỚC khi nộp — SRS §14)
            var consentBody = new
            {
                HtxTenantId = request.HtxTenantId,
                DocumentType = "Charter",
                DocumentVersion = charterVersion
            };
            var consentResponse = await PostWithTokenAsync(
                "api/membership/consent", consentBody, customerToken, ct);
            if (!consentResponse.IsSuccessStatusCode)
            {
                var consentError = await ReadErrorAsync(consentResponse, ct);
                return (null, consentError ?? "Không thể ghi nhận xác nhận Điều lệ.");
            }

            // 2. Tạo hồ sơ
            var appResponse = await PostWithTokenAsync(
                "api/membership/applications", request, customerToken, ct);

            if (appResponse.StatusCode == HttpStatusCode.Conflict)
            {
                var conflictError = await ReadErrorAsync(appResponse, ct);
                return (null, conflictError ?? "Bạn đã có hồ sơ đang xét duyệt cho HTX này.");
            }
            if (!appResponse.IsSuccessStatusCode)
            {
                var error = await ReadErrorAsync(appResponse, ct);
                _logger.LogWarning("Create application failed: {Status} {Error}", appResponse.StatusCode, error);
                return (null, error ?? $"Tạo hồ sơ thất bại (HTTP {appResponse.StatusCode}).");
            }

            var result = await appResponse.Content.ReadFromJsonAsync<CreateApplicationResultBody>(cancellationToken: ct);
            _logger.LogInformation("Membership application {ApplicationId} created", result?.ApplicationId);
            return (result?.ApplicationId, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Create application exception");
            return (null, "Lỗi kết nối khi tạo hồ sơ. Vui lòng thử lại.");
        }
    }

    /// <summary>POST /api/membership/applications/{id}/submit — nộp hồ sơ (Draft → Submitted).</summary>
    public async Task<(bool Success, string? Error)> SubmitApplicationAsync(
        string customerToken,
        Guid applicationId,
        CancellationToken ct = default)
    {
        try
        {
            var response = await PostWithTokenAsync(
                $"api/membership/applications/{applicationId}/submit", null, customerToken, ct);
            if (!response.IsSuccessStatusCode)
            {
                var error = await ReadErrorAsync(response, ct);
                return (false, error ?? $"Nộp hồ sơ thất bại (HTTP {response.StatusCode}).");
            }
            return (true, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Submit application exception");
            return (false, "Lỗi kết nối khi nộp hồ sơ. Vui lòng thử lại.");
        }
    }

    /// <summary>
    /// GET /api/customer-identity/me (forward sang ShopERP) — lấy FullName/PhoneNumber
    /// của user đang đăng nhập để prefill form đăng ký (2026-12-14). Fail-open: null khi lỗi.
    /// </summary>
    public async Task<MyIdentityDto?> GetMyIdentityAsync(string customerToken, CancellationToken ct = default)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "api/customer-identity/me");
            request.Headers.Add("X-Customer-Token", customerToken);
            var resp = await _httpClient.SendAsync(request, ct);
            if (!resp.IsSuccessStatusCode) return null;
            return await resp.Content.ReadFromJsonAsync<MyIdentityDto>(cancellationToken: ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "GetMyIdentity failed (non-blocking — form vẫn nhập tay được)");
            return null;
        }
    }

    // ── Applicant tracking (CE-2.4): "Hồ sơ gia nhập của tôi" ───────────────

    /// <summary>GET /api/membership/applications/my — hồ sơ của applicant trên MỌI HTX (cross-tenant có chủ đích).</summary>
    public async Task<List<MyApplicationDto>> GetMyApplicationsAsync(string customerToken, CancellationToken ct = default)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "api/membership/applications/my");
            request.Headers.Add("X-Customer-Token", customerToken);
            var resp = await _httpClient.SendAsync(request, ct);
            if (!resp.IsSuccessStatusCode) return new List<MyApplicationDto>();
            var body = await resp.Content.ReadAsStringAsync(ct);
            return JsonSerializer.Deserialize<List<MyApplicationDto>>(body,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? new List<MyApplicationDto>();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "GetMyApplications failed");
            return new List<MyApplicationDto>();
        }
    }

    /// <summary>POST /api/membership/applications/{id}/resubmit — nộp lại sau khi bổ sung (NeedInfo → Submitted).</summary>
    public async Task<(bool Success, string? Error)> ResubmitApplicationAsync(
        string customerToken,
        Guid applicationId,
        CancellationToken ct = default)
    {
        try
        {
            var response = await PostWithTokenAsync(
                $"api/membership/applications/{applicationId}/resubmit", null, customerToken, ct);
            if (!response.IsSuccessStatusCode)
            {
                var error = await ReadErrorAsync(response, ct);
                return (false, error ?? $"Nộp lại hồ sơ thất bại (HTTP {response.StatusCode}).");
            }
            return (true, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Resubmit application exception");
            return (false, "Lỗi kết nối khi nộp lại hồ sơ. Vui lòng thử lại.");
        }
    }

    /// <summary>
    /// POST /api/membership/applications/{id}/documents — đính kèm tài liệu xác nhận
    /// (chữ ký online / scan form giấy) vào hồ sơ (SRS §17.2). Applicant sở hữu hồ sơ.
    /// </summary>
    public async Task<(bool Success, string? Error)> AttachDocumentAsync(
        string customerToken,
        Guid applicationId,
        string documentType,
        string documentVersion,
        string storageReference,
        string? hash = null,
        Guid? vaultDocumentId = null,
        CancellationToken ct = default)
    {
        try
        {
            var body = new AttachDocumentRequestDto(documentType, documentVersion, storageReference, hash, vaultDocumentId);
            var response = await PostWithTokenAsync(
                $"api/membership/applications/{applicationId}/documents", body, customerToken, ct);

            if (!response.IsSuccessStatusCode)
            {
                var error = await ReadErrorAsync(response, ct);
                return (false, error ?? $"Đính kèm tài liệu thất bại (HTTP {response.StatusCode}).");
            }
            return (true, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Attach document exception");
            return (false, "Lỗi kết nối khi đính kèm tài liệu. Vui lòng thử lại.");
        }
    }

    // ── CE-2.3: "HTX của tôi" + member statement (UC-POR-02) ───────────────

    /// <summary>GET /api/membership/members/my — các HTX đang tham gia (multi-HTX selector).</summary>
    public async Task<List<MyMembershipDto>> GetMyMembershipsAsync(string customerToken, CancellationToken ct = default)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "api/membership/members/my");
            request.Headers.Add("X-Customer-Token", customerToken);
            var resp = await _httpClient.SendAsync(request, ct);
            if (!resp.IsSuccessStatusCode) return new List<MyMembershipDto>();
            var body = await resp.Content.ReadAsStringAsync(ct);
            return JsonSerializer.Deserialize<List<MyMembershipDto>>(body,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? new List<MyMembershipDto>();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "GetMyMemberships failed");
            return new List<MyMembershipDto>();
        }
    }

    /// <summary>GET /api/member/{memberId}/statement — statement minh họa chưa quyết toán.</summary>
    public async Task<MemberStatementDto?> GetStatementAsync(
        string customerToken, Guid memberId, DateTime? from = null, DateTime? to = null,
        CancellationToken ct = default)
    {
        try
        {
            var uri = $"api/member/{memberId}/statement";
            if (from is not null) uri += $"?from={from.Value:O}";
            if (to is not null) uri += $"{(from is null ? "?" : "&")}to={to.Value:O}";
            var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Add("X-Customer-Token", customerToken);
            var resp = await _httpClient.SendAsync(request, ct);
            if (!resp.IsSuccessStatusCode) return null;
            return await resp.Content.ReadFromJsonAsync<MemberStatementDto>(cancellationToken: ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "GetStatement failed for member {MemberId}", memberId);
            return null;
        }
    }

    /// <summary>GET /api/member/{memberId}/transactions — giao dịch nội bộ + hoa hồng trong kỳ.</summary>
    public async Task<List<MemberTransactionDto>> GetTransactionsAsync(
        string customerToken, Guid memberId, DateTime? from = null, DateTime? to = null,
        CancellationToken ct = default)
    {
        try
        {
            var uri = $"api/member/{memberId}/transactions";
            if (from is not null) uri += $"?from={from.Value:O}";
            if (to is not null) uri += $"{(from is null ? "?" : "&")}to={to.Value:O}";
            var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Add("X-Customer-Token", customerToken);
            var resp = await _httpClient.SendAsync(request, ct);
            if (!resp.IsSuccessStatusCode) return new List<MemberTransactionDto>();
            var body = await resp.Content.ReadAsStringAsync(ct);
            return JsonSerializer.Deserialize<List<MemberTransactionDto>>(body,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? new List<MemberTransactionDto>();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "GetTransactions failed for member {MemberId}", memberId);
            return new List<MemberTransactionDto>();
        }
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    private async Task<HttpResponseMessage> PostWithTokenAsync(
        string uri, object? body, string customerToken, CancellationToken ct)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, uri);
        request.Headers.Add("X-Customer-Token", customerToken);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return await _httpClient.SendAsync(request, ct);
    }

    private static async Task<string?> ReadErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var body = await response.Content.ReadFromJsonAsync<ErrorBody>(cancellationToken: ct);
            return body?.Error;
        }
        catch
        {
            return null;
        }
    }

    // ── Local DTOs ──────────────────────────────────────────────────────────

    private sealed record CreateApplicationResultBody(Guid? ApplicationId);
    private sealed record ErrorBody(string? Error);
}

/// <summary>Request DTO mirrors CoreHub CreateMembershipApplicationRequest (camelCase enums).</summary>
public sealed record CreateMembershipApplicationRequestDto(
    Guid HtxTenantId,
    string MembershipType,
    string FullName,
    string PhoneNumber,
    string? Email,
    string? Region,
    string ExpectedRole,
    Guid? BusinessTenantId = null,
    string? CharterVersion = null,
    string? ConsentVersion = null);

/// <summary>HTX profile DTO (charter version + url — public, no PII).</summary>
public sealed record HtxProfileDto(
    Guid Id,
    Guid HtxTenantId,
    string CharterVersion,
    string TermsVersion,
    string? CharterUrl);

/// <summary>Request DTO mirrors AttachMembershipDocumentRequest (DV-1: += VaultDocumentId reuse).</summary>
public sealed record AttachDocumentRequestDto(
    string DocumentType,
    string DocumentVersion,
    string StorageReference,
    string? Hash = null,
    Guid? VaultDocumentId = null);

/// <summary>2026-12-14: subset của CustomerIdentityResponse — chỉ cần field prefill form.</summary>
public sealed record MyIdentityDto(
    Guid CustomerId,
    string? FullName,
    string? PhoneNumber);

/// <summary>CE-2.4: Application của applicant (GET /api/membership/applications/my — mirrors MembershipApplicationDto).</summary>
public sealed record MyApplicationDto(
    Guid Id,
    Guid HtxTenantId,
    Guid ApplicantCustomerId,
    Guid? BusinessTenantId,
    string MembershipType,
    string Status,
    string FullName,
    string PhoneNumber,
    string? Email,
    string? Region,
    string ExpectedRole,
    string IdentityVerificationLevel,
    string ConsentVersion,
    string CharterVersion,
    string CapitalFeeStatus,
    DateTime? SubmittedAt,
    Guid? ReviewedByUserId,
    DateTime? ReviewedAt,
    string? RejectionReason,
    string? NeedInfoReason,
    DateTime CreatedAt);

/// <summary>CE-2.3: Membership của user (GET /api/membership/members/my — mirrors MemberDto).</summary>
public sealed record MyMembershipDto(
    Guid Id,
    Guid HtxTenantId,
    string MembershipType,
    string MemberNumber,
    string Status,
    DateTime JoinedAt,
    decimal? CapitalContributionAmount);

/// <summary>Dashboard P1: money story waterfall — mirrors server MemberMoneyStoryDto.</summary>
public sealed record MemberMoneyStoryDto(
    string Period,
    string RunStatus,
    string? ResolutionRef,
    decimal TotalDistributable,
    decimal FundTrich,
    decimal OtherTrich,
    decimal Remainder,
    decimal PatronagePool,
    decimal CapitalPool,
    decimal Undistributed,
    decimal? MyPatronageAmount,
    decimal? MyCapitalAmount,
    decimal? MyWithheldAmount,
    decimal? MyNetAmount,
    decimal? MyWeightedShare,
    decimal? MyCapitalShare);

/// <summary>CE-2.3: Statement mirrors MemberStatementDto (camelCase).</summary>
public sealed record MemberStatementDto(
    Guid MemberId,
    string MemberNumber,
    string LegalMemberType,
    string MemberStatus,
    Guid HtxTenantId,
    decimal? CommittedCapital,
    decimal ContributedCapital,
    decimal? RemainingCapital,
    decimal? UsageAmount,
    decimal? LaborAmount,
    decimal? WeightedShare,
    decimal? EstimatedBenefit,
    bool FinancialsPublished,
    decimal? FundClosingBalance,
    decimal? SettledAmount,
    List<string>? SettledPeriods,
    MemberMoneyStoryDto? MoneyStory,
    decimal? UsageWeight,
    decimal? LaborWeight,
    decimal? TotalUsage,
    decimal? TotalLabor,
    DateTime ComputedAt,
    List<string> Disclaimers);

/// <summary>CE-2.3: Transaction row mirrors MemberTransactionDto.</summary>
public sealed record MemberTransactionDto(
    Guid Id,
    DateTime Date,
    string Kind,
    decimal Amount,
    string? DocumentRef);
