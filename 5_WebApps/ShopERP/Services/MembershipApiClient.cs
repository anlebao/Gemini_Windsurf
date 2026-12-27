using System.Net.Http.Json;
using Microsoft.AspNetCore.Components.Authorization;
using VanAn.CoreHub.Services;

namespace VanAn.ShopERP.Services;

/// <summary>
/// Membership Infrastructure (2026-09-29): ShopERP client cho Gateway membership endpoints (HTX review).
/// Mint JWT với role "Owner" (HtxMembershipOfficer — HTX quyết định kết nạp, KHÔNG phải SystemAdmin —
/// SRS §3.1, §6.5). tenant_id lấy từ claims của user đang đăng nhập (Owner của tenant HTX).
/// Các endpoint: applications queue (list/approve/reject/request-info), member registry (list/lifecycle).
/// </summary>
public sealed class MembershipApiClient : GatewayAdminApiClientBase
{
    public MembershipApiClient(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        IJwtTokenService jwtTokenService,
        AuthenticationStateProvider authStateProvider,
        ILogger<MembershipApiClient> logger)
        : base(httpClientFactory, configuration, jwtTokenService, authStateProvider, logger) { }

    protected override string GatewayRole => "Owner";

    // ── Applications (SRS §15 dashboard) ────────────────────────────────────

    /// <summary>GET /api/membership/applications?status= — queue xét duyệt của HTX.</summary>
    public async Task<List<MembershipApplicationApiDto>> ListApplicationsAsync(string? status = null, CancellationToken ct = default)
    {
        var uri = status is null ? "api/membership/applications" : $"api/membership/applications?status={status}";
        var req = await CreateRequestAsync(HttpMethod.Get, uri);
        return await SendAndReadAsync<List<MembershipApplicationApiDto>>(HttpClient, req, ct) ?? new();
    }

    /// <summary>POST /api/membership/applications/{id}/approve — duyệt + kích hoạt Member.
    /// overrideReason (HTX Admission Rules 2026-12-24): bắt buộc khi hồ sơ vi phạm blocker rule — ghi audit.</summary>
    public async Task<Guid> ApproveAsync(Guid applicationId, string? overrideReason = null, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, $"api/membership/applications/{applicationId}/approve",
            new { OverrideReason = overrideReason });
        var result = await SendAndReadAsync<ApproveResultApiDto>(HttpClient, req, ct)
            ?? throw new InvalidOperationException("Approve returned empty response.");
        return result.MemberId;
    }

    /// <summary>POST /api/membership/applications/{id}/reject — từ chối (kèm lý do).</summary>
    public async Task RejectAsync(Guid applicationId, string reason, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, $"api/membership/applications/{applicationId}/reject",
            new { Reason = reason });
        var resp = await HttpClient.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            string body = await resp.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException(FormatApiError(body, (int)resp.StatusCode));
        }
    }

    /// <summary>GET /api/membership/applications/{id}/documents — giấy tờ đính kèm (DV-1: StorageReference = presigned URL xem được; VaultDocumentId nếu reuse từ vault).</summary>
    public async Task<List<MembershipDocumentApiDto>> ListDocumentsAsync(Guid applicationId, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Get, $"api/membership/applications/{applicationId}/documents");
        return await SendAndReadAsync<List<MembershipDocumentApiDto>>(HttpClient, req, ct) ?? new();
    }

    /// <summary>POST /api/membership/applications/{id}/request-info — yêu cầu bổ sung.</summary>
    public async Task RequestMoreInfoAsync(Guid applicationId, string reason, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, $"api/membership/applications/{applicationId}/request-info",
            new { Reason = reason });
        var resp = await HttpClient.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            string body = await resp.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException(FormatApiError(body, (int)resp.StatusCode));
        }
    }

    // ── HtxProfile (SRS §14 — Điều lệ versioning) ───────────────────────────

    /// <summary>GET /api/membership/htx-profile — hồ sơ HTX của tenant đang đăng nhập (null nếu chưa đăng ký).</summary>
    public async Task<HtxProfileApiDto?> GetMyProfileAsync(CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Get, "api/membership/htx-profile");
        var resp = await HttpClient.SendAsync(req, ct);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<HtxProfileApiDto>(GatewayJsonOptions, ct);
    }

    /// <summary>POST /api/membership/htx-profile — đánh dấu tenant là HTX + version Điều lệ ban đầu.</summary>
    public async Task<HtxProfileApiDto> CreateProfileAsync(string charterVersion, string termsVersion, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, "api/membership/htx-profile",
            new { CharterVersion = charterVersion, TermsVersion = termsVersion });
        return await SendAndReadAsync<HtxProfileApiDto>(HttpClient, req, ct)
            ?? throw new InvalidOperationException("CreateProfile returned empty response.");
    }

    /// <summary>PUT /api/membership/htx-profile/charter — cập nhật Điều lệ.</summary>
    public async Task UpdateCharterAsync(string charterVersion, string? charterUrl, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Put, "api/membership/htx-profile/charter",
            new { CharterVersion = charterVersion, CharterUrl = charterUrl });
        var resp = await HttpClient.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
    }

    /// <summary>PUT /api/membership/htx-profile/terms — cập nhật điều kiện gia nhập.</summary>
    public async Task UpdateTermsAsync(string termsVersion, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Put, "api/membership/htx-profile/terms",
            new { TermsVersion = termsVersion });
        var resp = await HttpClient.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
    }

    // ── HTX Admission Rules (2026-12-24 — OQ#4: Owner HTX tự cấu hình) ─────────
    /// <summary>GET /api/membership/admission-rules — rulesets của HTX (gồm inactive history).</summary>
    public async Task<List<AdmissionRuleSetApiDto>> ListAdmissionRulesAsync(CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Get, "api/membership/admission-rules");
        return await SendAndReadAsync<List<AdmissionRuleSetApiDto>>(HttpClient, req, ct) ?? new();
    }
    /// <summary>POST /api/membership/admission-rules — tạo ruleset version mới (ruleset cũ cùng loại tự deactivate).</summary>
    public async Task CreateAdmissionRuleAsync(UpsertAdmissionRuleApiRequest request, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, "api/membership/admission-rules", request);
        var resp = await HttpClient.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            string body = await resp.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException(FormatApiError(body, (int)resp.StatusCode));
        }
    }
    /// <summary>POST /api/membership/admission-rules/{id}/deactivate — ngừng enforce.</summary>
    public async Task DeactivateAdmissionRuleAsync(Guid ruleSetId, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, $"api/membership/admission-rules/{ruleSetId}/deactivate");
        var resp = await HttpClient.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
    }
    /// <summary>GET /api/membership/applications/{id}/rule-check — preview violations (null = HTX chưa cấu hình rule).</summary>
    public async Task<AdmissionRuleCheckApiDto?> GetRuleCheckAsync(Guid applicationId, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Get, $"api/membership/applications/{applicationId}/rule-check");
        var resp = await HttpClient.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<AdmissionRuleCheckApiDto>(GatewayJsonOptions, ct);
    }
    // ── Member registry (SRS §17) ───────────────────────────────────────────

    /// <summary>GET /api/membership/members — sổ đăng ký thành viên của HTX.</summary>
    public async Task<List<MemberApiDto>> ListMembersAsync(string? status = null, CancellationToken ct = default)
    {
        var uri = status is null ? "api/membership/members" : $"api/membership/members?status={status}";
        var req = await CreateRequestAsync(HttpMethod.Get, uri);
        return await SendAndReadAsync<List<MemberApiDto>>(HttpClient, req, ct) ?? new();
    }

    /// <summary>POST /api/membership/members/{id}/suspend — tạm đình chỉ.</summary>
    public async Task SuspendMemberAsync(Guid memberId, string reason, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, $"api/membership/members/{memberId}/suspend",
            new { Reason = reason });
        var resp = await HttpClient.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
    }

    /// <summary>POST /api/membership/members/{id}/reactivate — khôi phục.</summary>
    public async Task ReactivateMemberAsync(Guid memberId, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, $"api/membership/members/{memberId}/reactivate");
        var resp = await HttpClient.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
    }

    // ── Member-as-User (2026-12-30): officer cấp/reset tài khoản + xem hộ ─────

    /// <summary>POST /api/membership/members/{id}/account — cấp tk ShopERP cho member (pass mặc định Demo@2026, member bắt buộc đổi lần đầu).</summary>
    public async Task<MemberAccountApiDto> ProvisionMemberAccountAsync(Guid memberId, string? username = null, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, $"api/membership/members/{memberId}/account",
            username is null ? null : new { Username = username });
        return await SendAndReadAsync<MemberAccountApiDto>(HttpClient, req, ct)
            ?? throw new InvalidOperationException("ProvisionMemberAccount returned empty response.");
    }

    /// <summary>POST /api/membership/members/{id}/account/reprovision — reset pass về Demo@2026 + revoke JWT cũ.</summary>
    public async Task<MemberAccountApiDto> ReprovisionMemberAccountAsync(Guid memberId, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, $"api/membership/members/{memberId}/account/reprovision");
        return await SendAndReadAsync<MemberAccountApiDto>(HttpClient, req, ct)
            ?? throw new InvalidOperationException("ReprovisionMemberAccount returned empty response.");
    }

    /// <summary>GET /api/membership/members/{id}/statement — officer "xem hộ" statement member của HTX mình.</summary>
    public async Task<OfficerMemberStatementApiDto?> GetMemberStatementAsync(Guid memberId, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Get, $"api/membership/members/{memberId}/statement");
        var resp = await HttpClient.SendAsync(req, ct);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<OfficerMemberStatementApiDto>(GatewayJsonOptions, ct);
    }
}

// ── DTOs (mirror Gateway MembershipApplicationDto/MemberDto — camelCase + string enums) ──

public sealed record MembershipApplicationApiDto(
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
    string? AdmissionOverrideReason,
    string? AdmissionRuleViolationsSnapshot,
    DateTime CreatedAt);

public sealed record MemberApiDto(
    Guid Id,
    Guid HtxTenantId,
    Guid? MemberCustomerId,
    Guid? MemberTenantId,
    string MembershipType,
    string MemberNumber,
    string Status,
    DateTime JoinedAt,
    DateTime? ApprovedAt,
    DateTime? EffectiveAt,
    DateTime? TerminatedAt,
    string? StatusReason,
    decimal? CapitalContributionAmount, // 2026-10-02: vốn góp cam kết (Luồng 2)
    string? DisplayName = null, // QC #215: tên member (customer fullname / tenant name) — server resolve
    Guid? MemberUserId = null); // Member-as-User: tài khoản ShopERP đã cấp (null = chưa cấp)

public sealed record ApproveResultApiDto(Guid MemberId);

/// <summary>Member-as-User: kết quả cấp/reset tài khoản member.</summary>
public sealed record MemberAccountApiDto(
    Guid MemberId, string MemberNumber, Guid UserId, string Username, bool MustChangePassword);

/// <summary>Officer "xem hộ" — slim mirror của MemberStatementDto (chỉ field hiển thị).</summary>
public sealed record OfficerMemberStatementApiDto(
    Guid MemberId, string MemberNumber, string LegalMemberType, string MemberStatus,
    decimal? CommittedCapital, decimal ContributedCapital, decimal? RemainingCapital,
    decimal? UsageAmount, decimal? LaborAmount, decimal? WeightedShare,
    decimal? EstimatedBenefit, bool FinancialsPublished, decimal? FundClosingBalance,
    decimal? SettledAmount, IReadOnlyList<string> SettledPeriods,
    OfficerMoneyStoryApiDto? MoneyStory,
    IReadOnlyList<string> Disclaimers);

/// <summary>Slim mirror MemberMoneyStoryDto cho xem hộ.</summary>
public sealed record OfficerMoneyStoryApiDto(
    string Period, string RunStatus, string? ResolutionRef,
    decimal TotalDistributable, decimal PatronagePool, decimal CapitalPool,
    decimal? MyPatronageAmount, decimal? MyCapitalAmount,
    decimal? MyWithheldAmount, decimal? MyNetAmount);

/// <summary>DV-1: giấy tờ đính kèm hồ sơ — StorageReference = presigned URL (Gateway resolve từ R2 key).</summary>
public sealed record MembershipDocumentApiDto(
    Guid Id,
    Guid HtxTenantId,
    Guid ApplicationId,
    string DocumentType,
    string DocumentVersion,
    string StorageReference,
    string? Hash,
    DateTime CreatedAt,
    Guid? VaultDocumentId = null);

public sealed record HtxProfileApiDto(
    Guid Id,
    Guid HtxTenantId,
    string CharterVersion,
    string TermsVersion,
    string? CharterUrl);

// ── HTX Admission Rules DTOs (2026-12-24) ──
public sealed record AdmissionRuleSetApiDto(
    Guid Id,
    string MembershipType,
    string? RequiredVerificationLevel,
    bool CapitalFeeMustBeSatisfied,
    string? AllowedRegions,
    string? AllowedExpectedRoles,
    int? MaxActiveMembers,
    DateTime EffectiveFrom,
    bool IsActive,
    DateTime CreatedAt);
public sealed record UpsertAdmissionRuleApiRequest(
    string MembershipType,
    string? RequiredVerificationLevel,
    bool CapitalFeeMustBeSatisfied,
    string? AllowedRegions,
    string? AllowedExpectedRoles,
    int? MaxActiveMembers,
    DateTime EffectiveFrom);
public sealed record AdmissionRuleCheckApiDto(
    bool HasViolations,
    bool HasBlockers,
    List<AdmissionRuleCheckItemApiDto> Violations);
public sealed record AdmissionRuleCheckItemApiDto(
    string Code,
    string Severity,
    string Message);
