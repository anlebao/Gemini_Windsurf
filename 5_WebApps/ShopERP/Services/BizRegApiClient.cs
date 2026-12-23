using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Authorization;
using VanAn.CoreHub.Services;

namespace VanAn.ShopERP.Services;

// ── DTOs mirror Gateway JSON (camelCase + JsonStringEnumConverter → strings) ──

public sealed record BizRegCaseDto(Guid Id, string Kind, string Form, string Status,
    string SubMode, string? CaseMailAlias, string? PortalDossierRef, Guid? LinkedTenantId,
    string? ProfileJson, string? DossierVersionNote, DateTime? SubmittedAt, DateTime? IssuedAt,
    string? IssuedTaxCode, string? IssuedGcnUrl, string? CloseReason, DateTime CreatedAt);

public sealed record BizRegMemberDto(Guid Id, Guid CaseId, string FullName, string? CccdNumber,
    string? Address, decimal? CapitalShare, decimal? SharePercent,
    bool IsLegalRepresentative, bool IsBeneficialOwner,
    DateTime? DateOfBirth = null, string? Gender = null, string? Phone = null,
    string? Email = null, string? Ward = null, string? City = null);

/// <summary>BR-9 Phase 2: input cho member add/update — person details cho portal-autofill.</summary>
public sealed record BizRegMemberInput(string FullName, string? CccdNumber, string? Address,
    decimal? CapitalShare, decimal? SharePercent,
    bool IsLegalRepresentative, bool IsBeneficialOwner,
    DateTime? DateOfBirth = null, string? Gender = null, string? Phone = null,
    string? Email = null, string? Ward = null, string? City = null);

public sealed record BizRegDocDto(Guid Id, Guid CaseId, string DocKind, string R2Key,
    string? ExtractedJson, bool VerifiedByAdmin, Guid? VerifiedBy, DateTime? VerifiedAt,
    string? Url = null);

public sealed record BizRegHistoryDto(string FromStatus, string ToStatus, Guid? ByUserId,
    DateTime At, string? Note, string Source);

public sealed record BizRegCaseDetailDto(BizRegCaseDto Case, List<BizRegMemberDto> Members,
    List<BizRegDocDto> Docs, List<BizRegHistoryDto> History);

public sealed record BizRegPackDocDto(Guid Id, string Title, string? Code,
    int TemplateVersion, DateTime GeneratedAt, string? SourceRef, bool PendingLegalReview);

public sealed record BizRegProcedureDto(string Code, string Name, string Kind, string Form,
    string[] RequiredDocKinds, string[] DossierTemplateCodes, string[] PostIssueChecklist);

public sealed record BizRegAllowedTransitionsDto(string Status, string[] Allowed);

public sealed record BizRegVsicDto(string Code, string Name, bool IsConditional, string? ConditionNote);

/// <summary>Mail ingest (BR-5) — mirror RegistrationMail JSON (enums → string).</summary>
public sealed record BizRegMailDto(Guid Id, string MessageId, Guid? CaseId, string? ToAlias,
    string? FromAddress, string? Subject, string Classification, string? SuggestedStatus,
    double Confidence, string? ParsedFieldsJson, string? EmlR2Key, Guid? MailDocId,
    bool AttachmentPending, string Source, DateTime ReceivedAt, string Suggestion);

/// <summary>Đếm mail Pending theo case — mirror GET mails/pending-summary.</summary>
public sealed record BizRegPendingMailSummaryDto(int Total, int Unmatched,
    Dictionary<Guid, int> PerCase);

/// <summary>BR-6: tenant hit cho wizard amendment picker — từ GET /api/tenants/search.</summary>
public sealed record BizRegTenantHitDto(Guid Id, string Name, string? Address);

/// <summary>BR-6: checklist hậu kiểm — mirror { items, done } của post-issue-checklist.</summary>
public sealed record BizRegChecklistDto(List<string> Items, List<string> Done);

/// <summary>BR-8: field schema cho profile form có cấu trúc — mirror ProfileFieldDef.</summary>
public sealed record BizRegProfileFieldDto(string Key, string Label, string Type,
    bool Required, string? Help);

/// <summary>BR-8: kết quả upload ảnh qua /api/v1/images/upload?folder=bizreg.</summary>
public sealed record BizRegImageUploadDto(string? Url, string? Key);

/// <summary>
/// BR-4 console surface — mọi mutation đi qua Gateway API (stop rule: no business logic in pages).
/// bUnit mock interface này.
/// </summary>
public interface IBizRegApiClient
{
    Task<IReadOnlyList<BizRegCaseDto>> ListCasesAsync(string? status, string? kind, string? q,
        int page, int pageSize, CancellationToken ct = default);
    Task<BizRegCaseDto?> CreateCaseAsync(string kind, string form, string submissionMode,
        Guid? linkedTenantId, CancellationToken ct = default);
    Task<BizRegCaseDetailDto?> GetCaseAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<string>> UpdateProfileAsync(Guid id, string profileJson, CancellationToken ct = default);
    Task<IReadOnlyList<string>> ValidateCaseAsync(Guid id, CancellationToken ct = default);
    Task<BizRegMemberDto?> AddMemberAsync(Guid id, BizRegMemberInput input, CancellationToken ct = default);
    Task<BizRegMemberDto?> UpdateMemberAsync(Guid id, Guid memberId, BizRegMemberInput input,
        CancellationToken ct = default);
    Task RemoveMemberAsync(Guid id, Guid memberId, CancellationToken ct = default);
    Task<BizRegDocDto?> AttachDocAsync(Guid id, string docKind, string r2Key, CancellationToken ct = default);
    Task VerifyDocAsync(Guid id, Guid docId, bool verified, CancellationToken ct = default);
    Task<bool> RunOcrAsync(Guid id, Guid docId, CancellationToken ct = default);
    Task TransitionAsync(Guid id, string toStatus, string? note, string? closeReason, CancellationToken ct = default);
    Task<BizRegAllowedTransitionsDto?> GetAllowedTransitionsAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<BizRegPackDocDto>> GeneratePackAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<BizRegPackDocDto>> ListPackAsync(Guid id, CancellationToken ct = default);
    Task<string?> GetPrintHtmlAsync(Guid id, Guid docId, CancellationToken ct = default);
    Task<string?> GetGuidePrintHtmlAsync(Guid id, CancellationToken ct = default);
    Task<string?> GetGuideMarkdownAsync(Guid id, CancellationToken ct = default);
    // BR-8: schema-driven profile form + doc upload trực tiếp
    Task<IReadOnlyList<BizRegProfileFieldDto>> GetProfileSchemaAsync(string kind, string form,
        CancellationToken ct = default);
    Task<BizRegImageUploadDto?> UploadBizRegImageAsync(Stream content, string fileName,
        string contentType, CancellationToken ct = default);
    Task<IReadOnlyList<BizRegProcedureDto>> GetProceduresAsync(CancellationToken ct = default);
    Task<IReadOnlyList<BizRegVsicDto>> SearchVsicAsync(string? q, CancellationToken ct = default);
    // BR-5 mails
    Task<IReadOnlyList<BizRegMailDto>> ListMailsAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<BizRegMailDto>> ListUnmatchedMailsAsync(CancellationToken ct = default);
    Task<BizRegPendingMailSummaryDto?> GetPendingMailSummaryAsync(CancellationToken ct = default);
    Task ApplyMailAsync(Guid mailId, string status, CancellationToken ct = default);
    Task DismissMailAsync(Guid mailId, CancellationToken ct = default);
    Task AssignMailAsync(Guid mailId, Guid caseId, CancellationToken ct = default);
    // BR-6 amendment + post-issuance
    Task<IReadOnlyList<BizRegTenantHitDto>> SearchTenantsAsync(string? name, CancellationToken ct = default);
    Task<string?> PrefillProfileAsync(Guid id, CancellationToken ct = default);
    Task RecordIssuedAsync(Guid id, string taxCode, string? gcnUrl, CancellationToken ct = default);
    Task<Guid?> ProvisionTenantAsync(Guid id, CancellationToken ct = default);
    Task LinkTenantAsync(Guid id, Guid tenantId, CancellationToken ct = default);
    Task SyncTenantAsync(Guid id, string? taxCode, CancellationToken ct = default);
    Task<BizRegChecklistDto?> GetChecklistAsync(Guid id, CancellationToken ct = default);
    Task ChecklistDoneAsync(Guid id, string item, CancellationToken ct = default);
    Task CompleteCaseAsync(Guid id, CancellationToken ct = default);
    // BR-9: canonical JSON cho portal autofill — trả raw JSON text để download file.
    Task<string?> GetPortalExportJsonAsync(Guid id, CancellationToken ct = default);
}

/// <summary>Gateway /api/v1/business-registration/* qua SystemAdmin JWT mint (audit G pattern).</summary>
public sealed class BizRegApiClient : GatewayAdminApiClientBase, IBizRegApiClient
{
    private const string Base = "api/v1/business-registration";

    public BizRegApiClient(IHttpClientFactory httpClientFactory, IConfiguration configuration,
        IJwtTokenService jwtTokenService, AuthenticationStateProvider authStateProvider,
        ILogger<BizRegApiClient> logger)
        : base(httpClientFactory, configuration, jwtTokenService, authStateProvider, logger) { }

    private async Task AuthorizeAsync()
    {
        var token = await MintSystemAdminTokenAsync();
        HttpClient.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
    }

    private sealed record ErrorsDto(List<string> Errors);
    private sealed record GuideDto(string Markdown);
    private sealed record CreatePackDto(List<BizRegPackDocDto> Docs);

    /// <summary>
    /// Controller trả error 2 shape không nhất quán: `{errors:[...]}` (validation endpoints)
    /// và `{error:"..."}` (generate-pack, OCR, transitions...). Parse cả hai — nếu không
    /// message thật bị nuốt, user chỉ thấy fallback vô nghĩa ("generate-pack failed").
    /// </summary>
    private static async Task<List<string>> ReadErrorsAsync(HttpResponseMessage res, CancellationToken ct)
    {
        try
        {
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
            if (doc.RootElement.TryGetProperty("errors", out var arr) && arr.ValueKind == JsonValueKind.Array)
                return arr.EnumerateArray().Select(e => e.GetString() ?? "")
                    .Where(s => s.Length > 0).ToList();
            if (doc.RootElement.TryGetProperty("error", out var single) && single.ValueKind == JsonValueKind.String)
                return new List<string> { single.GetString()! };
        }
        catch (JsonException) { }
        return new List<string>();
    }

    public async Task<IReadOnlyList<BizRegCaseDto>> ListCasesAsync(string? status, string? kind,
        string? q, int page, int pageSize, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        var url = $"{Base}/cases?page={page}&pageSize={pageSize}"
            + (status != null ? $"&status={status}" : "") + (kind != null ? $"&kind={kind}" : "")
            + (q != null ? $"&q={Uri.EscapeDataString(q)}" : "");
        return await HttpClient.GetFromJsonAsync<List<BizRegCaseDto>>(url, ct) ?? new();
    }

    public async Task<BizRegCaseDto?> CreateCaseAsync(string kind, string form,
        string submissionMode, Guid? linkedTenantId, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        var res = await HttpClient.PostAsJsonAsync($"{Base}/cases",
            new { Kind = kind, Form = form, SubmissionMode = submissionMode, LinkedTenantId = linkedTenantId }, ct);
        return res.IsSuccessStatusCode ? await res.Content.ReadFromJsonAsync<BizRegCaseDto>(ct) : null;
    }

    public async Task<BizRegCaseDetailDto?> GetCaseAsync(Guid id, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        var res = await HttpClient.GetAsync($"{Base}/cases/{id}", ct);
        return res.IsSuccessStatusCode ? await res.Content.ReadFromJsonAsync<BizRegCaseDetailDto>(ct) : null;
    }

    public async Task<IReadOnlyList<string>> UpdateProfileAsync(Guid id, string profileJson, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        var res = await HttpClient.PatchAsJsonAsync($"{Base}/cases/{id}/profile", new { ProfileJson = profileJson }, ct);
        if (res.IsSuccessStatusCode) return Array.Empty<string>();
        var errs = await ReadErrorsAsync(res, ct);
        return errs.Count > 0 ? errs : new List<string> { $"HTTP {(int)res.StatusCode}" };
    }

    public async Task<IReadOnlyList<string>> ValidateCaseAsync(Guid id, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        var errs = await HttpClient.GetFromJsonAsync<ErrorsDto>($"{Base}/cases/{id}/validation", ct);
        return errs?.Errors ?? new List<string>();
    }

    public async Task<BizRegMemberDto?> AddMemberAsync(Guid id, BizRegMemberInput input,
        CancellationToken ct = default)
    {
        await AuthorizeAsync();
        var res = await HttpClient.PostAsJsonAsync($"{Base}/cases/{id}/members", input, ct);
        return res.IsSuccessStatusCode ? await res.Content.ReadFromJsonAsync<BizRegMemberDto>(ct) : null;
    }

    public async Task<BizRegMemberDto?> UpdateMemberAsync(Guid id, Guid memberId,
        BizRegMemberInput input, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        var res = await HttpClient.PatchAsJsonAsync($"{Base}/cases/{id}/members/{memberId}", input, ct);
        return res.IsSuccessStatusCode ? await res.Content.ReadFromJsonAsync<BizRegMemberDto>(ct) : null;
    }

    public async Task RemoveMemberAsync(Guid id, Guid memberId, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        await HttpClient.DeleteAsync($"{Base}/cases/{id}/members/{memberId}", ct);
    }

    public async Task<BizRegDocDto?> AttachDocAsync(Guid id, string docKind, string r2Key, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        var res = await HttpClient.PostAsJsonAsync($"{Base}/cases/{id}/docs",
            new { DocKind = docKind, R2Key = r2Key }, ct);
        return res.IsSuccessStatusCode ? await res.Content.ReadFromJsonAsync<BizRegDocDto>(ct) : null;
    }

    public async Task VerifyDocAsync(Guid id, Guid docId, bool verified, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        await HttpClient.PostAsJsonAsync($"{Base}/cases/{id}/docs/{docId}/verify", new { Verified = verified }, ct);
    }

    public async Task<bool> RunOcrAsync(Guid id, Guid docId, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        var res = await HttpClient.PostAsync($"{Base}/cases/{id}/docs/{docId}/ocr", null, ct);
        return res.IsSuccessStatusCode;
    }

    public async Task TransitionAsync(Guid id, string toStatus, string? note, string? closeReason,
        CancellationToken ct = default)
    {
        await AuthorizeAsync();
        var res = await HttpClient.PostAsJsonAsync($"{Base}/cases/{id}/transition",
            new { ToStatus = toStatus, Note = note, CloseReason = closeReason }, ct);
        if (!res.IsSuccessStatusCode)
            throw new InvalidOperationException(await res.Content.ReadAsStringAsync(ct));
    }

    public async Task<BizRegAllowedTransitionsDto?> GetAllowedTransitionsAsync(Guid id, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        var res = await HttpClient.GetAsync($"{Base}/cases/{id}/allowed-transitions", ct);
        return res.IsSuccessStatusCode ? await res.Content.ReadFromJsonAsync<BizRegAllowedTransitionsDto>(ct) : null;
    }

    public async Task<IReadOnlyList<BizRegPackDocDto>> GeneratePackAsync(Guid id, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        var res = await HttpClient.PostAsync($"{Base}/cases/{id}/generate-pack", null, ct);
        if (res.IsSuccessStatusCode)
            return (await res.Content.ReadFromJsonAsync<CreatePackDto>(ct))?.Docs ?? new();
        var errs = await ReadErrorsAsync(res, ct);
        throw new InvalidOperationException(errs.Count > 0
            ? string.Join("; ", errs)
            : $"generate-pack failed (HTTP {(int)res.StatusCode})");
    }

    public async Task<IReadOnlyList<BizRegPackDocDto>> ListPackAsync(Guid id, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        return await HttpClient.GetFromJsonAsync<List<BizRegPackDocDto>>($"{Base}/cases/{id}/pack", ct) ?? new();
    }

    public async Task<string?> GetPrintHtmlAsync(Guid id, Guid docId, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        var res = await HttpClient.GetAsync($"{Base}/cases/{id}/pack/{docId}/print", ct);
        return res.IsSuccessStatusCode ? await res.Content.ReadAsStringAsync(ct) : null;
    }

    public async Task<string?> GetGuidePrintHtmlAsync(Guid id, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        var res = await HttpClient.GetAsync($"{Base}/cases/{id}/submission-guide/print", ct);
        return res.IsSuccessStatusCode ? await res.Content.ReadAsStringAsync(ct) : null;
    }

    public async Task<IReadOnlyList<BizRegProfileFieldDto>> GetProfileSchemaAsync(
        string kind, string form, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        var res = await HttpClient.GetAsync(
            $"{Base}/profile-schema?kind={Uri.EscapeDataString(kind)}&form={Uri.EscapeDataString(form)}", ct);
        return res.IsSuccessStatusCode
            ? await res.Content.ReadFromJsonAsync<List<BizRegProfileFieldDto>>(ct) ?? new()
            : new List<BizRegProfileFieldDto>();
    }

    /// <summary>Upload ảnh giấy tờ — endpoint AllowAnonymous (images/upload), trả {url,key} để attach.</summary>
    public async Task<BizRegImageUploadDto?> UploadBizRegImageAsync(
        Stream content, string fileName, string contentType, CancellationToken ct = default)
    {
        using var form = new MultipartFormDataContent();
        using var sc = new StreamContent(content);
        sc.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
        form.Add(sc, "file", fileName);
        var res = await HttpClient.PostAsync("api/v1/images/upload?folder=bizreg", form, ct);
        return res.IsSuccessStatusCode
            ? await res.Content.ReadFromJsonAsync<BizRegImageUploadDto>(ct) : null;
    }

    public async Task<string?> GetGuideMarkdownAsync(Guid id, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        var res = await HttpClient.GetAsync($"{Base}/cases/{id}/submission-guide", ct);
        return res.IsSuccessStatusCode
            ? (await res.Content.ReadFromJsonAsync<GuideDto>(ct))?.Markdown : null;
    }

    public async Task<IReadOnlyList<BizRegProcedureDto>> GetProceduresAsync(CancellationToken ct = default)
    {
        await AuthorizeAsync();
        return await HttpClient.GetFromJsonAsync<List<BizRegProcedureDto>>($"{Base}/procedures", ct) ?? new();
    }

    public async Task<IReadOnlyList<BizRegVsicDto>> SearchVsicAsync(string? q, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        return await HttpClient.GetFromJsonAsync<List<BizRegVsicDto>>(
            $"{Base}/vsic?q={Uri.EscapeDataString(q ?? "")}", ct) ?? new();
    }

    // ── BR-5 mails ─────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<BizRegMailDto>> ListMailsAsync(Guid id, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        return await HttpClient.GetFromJsonAsync<List<BizRegMailDto>>($"{Base}/cases/{id}/mails", ct) ?? new();
    }

    public async Task<IReadOnlyList<BizRegMailDto>> ListUnmatchedMailsAsync(CancellationToken ct = default)
    {
        await AuthorizeAsync();
        return await HttpClient.GetFromJsonAsync<List<BizRegMailDto>>($"{Base}/mails/unmatched", ct) ?? new();
    }

    public async Task<BizRegPendingMailSummaryDto?> GetPendingMailSummaryAsync(CancellationToken ct = default)
    {
        try
        {
            await AuthorizeAsync();
            return await HttpClient.GetFromJsonAsync<BizRegPendingMailSummaryDto>(
                $"{Base}/mails/pending-summary", ct);
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    public async Task ApplyMailAsync(Guid mailId, string status, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        (await HttpClient.PostAsJsonAsync($"{Base}/mails/{mailId}/apply", new { status }, ct))
            .EnsureSuccessStatusCode();
    }

    public async Task DismissMailAsync(Guid mailId, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        (await HttpClient.PostAsync($"{Base}/mails/{mailId}/dismiss", null, ct))
            .EnsureSuccessStatusCode();
    }

    public async Task AssignMailAsync(Guid mailId, Guid caseId, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        (await HttpClient.PostAsJsonAsync($"{Base}/mails/{mailId}/assign", new { caseId }, ct))
            .EnsureSuccessStatusCode();
    }

    // ── BR-6 amendment + post-issuance ─────────────────────────────────────

    private sealed record TenantSearchWrap(List<BizRegTenantHitDto>? Results);
    private sealed record ProvisionResultDto(Guid TenantId);

    public async Task<IReadOnlyList<BizRegTenantHitDto>> SearchTenantsAsync(
        string? name, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        var res = await HttpClient.GetFromJsonAsync<TenantSearchWrap>(
            $"api/tenants/search?name={Uri.EscapeDataString(name ?? "")}", ct);
        return res?.Results ?? new List<BizRegTenantHitDto>();
    }

    public async Task<string?> PrefillProfileAsync(Guid id, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        var res = await HttpClient.PostAsync($"{Base}/cases/{id}/prefill", null, ct);
        if (!res.IsSuccessStatusCode) return null;
        var el = await res.Content.ReadFromJsonAsync<JsonElement>(ct);
        return el.GetRawText();
    }

    public async Task RecordIssuedAsync(Guid id, string taxCode, string? gcnUrl,
        CancellationToken ct = default)
    {
        await AuthorizeAsync();
        (await HttpClient.PostAsJsonAsync($"{Base}/cases/{id}/issued",
            new { taxCode, gcnUrl }, ct)).EnsureSuccessStatusCode();
    }

    public async Task<Guid?> ProvisionTenantAsync(Guid id, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        var res = await HttpClient.PostAsync($"{Base}/cases/{id}/provision-tenant", null, ct);
        if (!res.IsSuccessStatusCode) return null;
        return (await res.Content.ReadFromJsonAsync<ProvisionResultDto>(ct))?.TenantId;
    }

    public async Task LinkTenantAsync(Guid id, Guid tenantId, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        (await HttpClient.PostAsJsonAsync($"{Base}/cases/{id}/link-tenant",
            new { tenantId }, ct)).EnsureSuccessStatusCode();
    }

    public async Task SyncTenantAsync(Guid id, string? taxCode, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        (await HttpClient.PostAsJsonAsync($"{Base}/cases/{id}/sync-tenant",
            new { taxCode }, ct)).EnsureSuccessStatusCode();
    }

    public async Task<BizRegChecklistDto?> GetChecklistAsync(Guid id, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        var res = await HttpClient.GetAsync($"{Base}/cases/{id}/post-issue-checklist", ct);
        return res.IsSuccessStatusCode
            ? await res.Content.ReadFromJsonAsync<BizRegChecklistDto>(ct) : null;
    }

    public async Task ChecklistDoneAsync(Guid id, string item, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        (await HttpClient.PostAsJsonAsync($"{Base}/cases/{id}/checklist/done",
            new { item }, ct)).EnsureSuccessStatusCode();
    }

    public async Task CompleteCaseAsync(Guid id, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        (await HttpClient.PostAsync($"{Base}/cases/{id}/complete", null, ct))
            .EnsureSuccessStatusCode();
    }

    public async Task<string?> GetPortalExportJsonAsync(Guid id, CancellationToken ct = default)
    {
        await AuthorizeAsync();
        var res = await HttpClient.GetAsync($"{Base}/cases/{id}/portal-export", ct);
        return res.IsSuccessStatusCode ? await res.Content.ReadAsStringAsync(ct) : null;
    }
}
