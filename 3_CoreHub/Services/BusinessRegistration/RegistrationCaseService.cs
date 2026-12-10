using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services.Ocr;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate;
using VanAn.Shared.Domain.Audit;
using CaseStatus = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.CaseStatus;

namespace VanAn.CoreHub.Services.BusinessRegistration;

/// <summary>
/// BR-2: case engine — CRUD + transition guard (domain matrix) + docs/members +
/// mail alias generation + DocsReady gate (checklist + verified) + OCR CCCD.
/// Boundary SRS §3.11: chỉ inject seam interfaces; case dùng pseudo-tenant → mọi
/// query IgnoreQueryFilters (precedent DocumentTemplateService).
/// </summary>

/// <summary>
/// Input cho AddMember/UpdateMember — gom tham số (BR-9 Phase 2 += person details).
/// </summary>
public sealed record CaseMemberInput(
    string FullName,
    string? CccdNumber,
    string? Address,
    decimal? CapitalShare,
    decimal? SharePercent,
    bool IsLegalRepresentative,
    bool IsBeneficialOwner,
    DateTime? DateOfBirth = null,
    string? Gender = null,
    string? Phone = null,
    string? Email = null,
    string? Ward = null,
    string? City = null);

public interface IRegistrationCaseService
{
    Task<BusinessRegistrationCase> CreateCaseAsync(
        BusinessRegistrationCase.CaseKind kind, BusinessRegistrationCase.LegalForm form,
        BusinessRegistrationCase.SubmissionMode subMode, Guid? linkedTenantId,
        string? createdBy, CancellationToken ct);

    Task<BusinessRegistrationCase?> GetCaseAsync(Guid caseId, CancellationToken ct);
    Task<IReadOnlyList<BusinessRegistrationCase>> ListCasesAsync(
        CaseStatus? status, BusinessRegistrationCase.CaseKind? kind,
        string? search, int page, int pageSize, CancellationToken ct);

    /// <summary>Cập nhật ProfileJson — trả lỗi cú pháp (rỗng = OK). Domain validation → ValidateCaseAsync.</summary>
    Task<IReadOnlyList<string>> UpdateProfileAsync(Guid caseId, string profileJson, CancellationToken ct);

    /// <summary>Domain validation theo strategy của case (FR-04) — dùng ở review/pack.</summary>
    Task<IReadOnlyList<string>> ValidateCaseAsync(Guid caseId, CancellationToken ct);

    Task<CaseMember> AddMemberAsync(Guid caseId, CaseMemberInput input, CancellationToken ct);
    Task<CaseMember> UpdateMemberAsync(Guid caseId, Guid memberId, CaseMemberInput input,
        CancellationToken ct);
    Task RemoveMemberAsync(Guid caseId, Guid memberId, CancellationToken ct);

    Task<CaseDocument> AttachDocumentAsync(Guid caseId, string docKind, string r2Key, CancellationToken ct);
    Task VerifyDocumentAsync(Guid docId, Guid userId, CancellationToken ct);
    Task UnverifyDocumentAsync(Guid docId, CancellationToken ct);

    /// <summary>Checklist DocsReady: đủ RequiredDocKinds + tất cả doc đã VerifiedByAdmin.</summary>
    Task<IReadOnlyList<string>> ValidateDocsReadyAsync(Guid caseId, CancellationToken ct);

    Task<BusinessRegistrationCase> TransitionAsync(Guid caseId, CaseStatus to, string? note,
        Guid? byUserId, string? closeReason, string source, CancellationToken ct);

    /// <summary>OCR CCCD → ExtractedJson — KHÔNG auto-verify (FR-03 human-review).</summary>
    Task<bool> RunCccdOcrAsync(Guid docId, CancellationToken ct);
}

public sealed class RegistrationCaseService(
    IVanAnDbContext db,
    RegistrationProcedureRegistry registry,
    IOcrAssistService? ocrAssist,
    ILogger<RegistrationCaseService> logger,
    IAuditTrailService? auditTrail = null,
    IR2StorageService? r2Storage = null) : IRegistrationCaseService
{
    /// <summary>Whitelist doc kinds (khớp comment CaseDocument.DocKind).</summary>
    private static readonly HashSet<string> DocKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        "cccd_front", "cccd_back", "gpdk_old", "gpdk_issued", "lease", "minutes",
        "auth_letter", "quyen_dia_diem", "chuong_trinh_hd", "email", "other"
    };

    private IQueryable<BusinessRegistrationCase> Cases =>
        db.BusinessRegistrationCases.IgnoreQueryFilters();

    // ── Case CRUD ──────────────────────────────────────────────────────────

    public async Task<BusinessRegistrationCase> CreateCaseAsync(
        BusinessRegistrationCase.CaseKind kind, BusinessRegistrationCase.LegalForm form,
        BusinessRegistrationCase.SubmissionMode subMode, Guid? linkedTenantId,
        string? createdBy, CancellationToken ct)
    {
        var c = BusinessRegistrationCase.Create(kind, form, subMode, linkedTenantId, createdBy);
        c.SetMailAlias(await BuildMailAliasAsync(c.Id, ct));
        db.BusinessRegistrationCases.Add(c);
        await db.SaveChangesAsync(ct);
        await TryAudit(a => a.LogCreateAsync(AuditableEntityType.BusinessRegistrationCase, c.Id,
            $"kind={kind};form={form};subMode={subMode};alias={c.CaseMailAlias}", $"BRC:{c.Id}", ct));
        return c;
    }

    public Task<BusinessRegistrationCase?> GetCaseAsync(Guid caseId, CancellationToken ct)
        => Cases.FirstOrDefaultAsync(c => c.Id == caseId && !c.IsDeleted, ct);

    public async Task<IReadOnlyList<BusinessRegistrationCase>> ListCasesAsync(
        CaseStatus? status, BusinessRegistrationCase.CaseKind? kind,
        string? search, int page, int pageSize, CancellationToken ct)
    {
        var q = Cases.Where(c => !c.IsDeleted);
        if (status.HasValue) q = q.Where(c => c.Status == status.Value);
        if (kind.HasValue) q = q.Where(c => c.Kind == kind.Value);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(c => c.ProfileJson.Contains(s) || (c.IssuedTaxCode != null && c.IssuedTaxCode.Contains(s)));
        }
        pageSize = Math.Clamp(pageSize, 1, 100);
        return await q.OrderByDescending(c => c.CreatedAt)
            .Skip(Math.Max(0, page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
    }

    // ── Profile ────────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<string>> UpdateProfileAsync(Guid caseId, string profileJson, CancellationToken ct)
    {
        var c = await RequireCase(caseId, ct);
        var parsed = CaseProfileData.TryParse(profileJson);
        if (parsed is null)
            return new[] { "profileJson không phải JSON hợp lệ theo schema CaseProfileData." };

        c.UpdateProfileJson(parsed.ToJson());
        await db.SaveChangesAsync(ct);
        return Array.Empty<string>();
    }

    public async Task<IReadOnlyList<string>> ValidateCaseAsync(Guid caseId, CancellationToken ct)
    {
        var c = await RequireCase(caseId, ct);
        var strategy = registry.ResolveForCase(c)
            ?? throw new InvalidOperationException($"Không có strategy cho kind={c.Kind} form={c.Form}.");
        var profile = CaseProfileData.TryParse(c.ProfileJson) ?? new CaseProfileData();
        var members = await MembersOf(caseId).ToListAsync(ct);
        var docs = await DocsOf(caseId).ToListAsync(ct);
        return strategy.ValidateProfile(profile, members, docs);
    }

    // ── Members ────────────────────────────────────────────────────────────

    public async Task<CaseMember> AddMemberAsync(Guid caseId, CaseMemberInput input, CancellationToken ct)
    {
        var c = await RequireCase(caseId, ct);
        var m = CaseMember.Create(c, input.FullName,
            input.IsLegalRepresentative, input.IsBeneficialOwner);
        m.Update(input.FullName, input.CccdNumber, input.Address, input.CapitalShare,
            input.SharePercent, input.IsLegalRepresentative, input.IsBeneficialOwner);
        m.UpdatePersonDetails(input.DateOfBirth, input.Gender, input.Phone, input.Email,
            input.Ward, input.City);
        db.BusinessRegistrationCaseMembers.Add(m);
        await db.SaveChangesAsync(ct);
        return m;
    }

    public async Task<CaseMember> UpdateMemberAsync(Guid caseId, Guid memberId,
        CaseMemberInput input, CancellationToken ct)
    {
        var m = await MembersOf(caseId).FirstOrDefaultAsync(x => x.Id == memberId, ct)
            ?? throw new KeyNotFoundException($"Member {memberId} không thuộc case {caseId}.");
        m.Update(input.FullName, input.CccdNumber, input.Address, input.CapitalShare,
            input.SharePercent, input.IsLegalRepresentative, input.IsBeneficialOwner);
        m.UpdatePersonDetails(input.DateOfBirth, input.Gender, input.Phone, input.Email,
            input.Ward, input.City);
        await db.SaveChangesAsync(ct);
        return m;
    }

    public async Task RemoveMemberAsync(Guid caseId, Guid memberId, CancellationToken ct)
    {
        var m = await MembersOf(caseId).FirstOrDefaultAsync(x => x.Id == memberId, ct)
            ?? throw new KeyNotFoundException($"Member {memberId} không thuộc case {caseId}.");
        db.BusinessRegistrationCaseMembers.Remove(m); // member là dữ liệu intake — hard delete
        await db.SaveChangesAsync(ct);
    }

    // ── Documents ──────────────────────────────────────────────────────────

    public async Task<CaseDocument> AttachDocumentAsync(Guid caseId, string docKind, string r2Key, CancellationToken ct)
    {
        if (!DocKinds.Contains(docKind))
            throw new ArgumentException($"docKind '{docKind}' không hợp lệ. Cho phép: {string.Join(", ", DocKinds)}.", nameof(docKind));
        var c = await RequireCase(caseId, ct);
        var d = CaseDocument.Create(c, docKind, r2Key);
        db.BusinessRegistrationCaseDocuments.Add(d);
        await db.SaveChangesAsync(ct);
        return d;
    }

    public async Task VerifyDocumentAsync(Guid docId, Guid userId, CancellationToken ct)
    {
        var d = await RequireDoc(docId, ct);
        d.MarkVerified(userId);
        await db.SaveChangesAsync(ct);
        await TryAudit(a => a.LogUpdateAsync(AuditableEntityType.BusinessRegistrationCase, d.CaseId,
            $"doc {docId} unverified", $"doc {docId} verified by {userId}", $"BRC:{d.CaseId}", ct));
    }

    public async Task UnverifyDocumentAsync(Guid docId, CancellationToken ct)
    {
        var d = await RequireDoc(docId, ct);
        d.Unverify();
        await db.SaveChangesAsync(ct);
    }

    // ── DocsReady gate + transitions ───────────────────────────────────────

    public async Task<IReadOnlyList<string>> ValidateDocsReadyAsync(Guid caseId, CancellationToken ct)
    {
        var c = await RequireCase(caseId, ct);
        var strategy = registry.ResolveForCase(c)
            ?? throw new InvalidOperationException($"Không có strategy cho kind={c.Kind} form={c.Form}.");
        var docs = await DocsOf(caseId).ToListAsync(ct);
        var errors = new List<string>();

        foreach (var kind in strategy.Definition.RequiredDocKinds)
        {
            var d = docs.FirstOrDefault(x => string.Equals(x.DocKind, kind, StringComparison.OrdinalIgnoreCase));
            if (d is null) { errors.Add($"Thiếu giấy tờ bắt buộc '{kind}'."); continue; }
            if (!d.VerifiedByAdmin) errors.Add($"Giấy tờ '{kind}' chưa được review/verify.");
        }
        return errors;
    }

    public async Task<BusinessRegistrationCase> TransitionAsync(Guid caseId, CaseStatus to,
        string? note, Guid? byUserId, string? closeReason, string source, CancellationToken ct)
    {
        var c = await RequireCase(caseId, ct);

        if (to == CaseStatus.DocsReady)
        {
            var problems = await ValidateDocsReadyAsync(caseId, ct);
            if (problems.Count > 0)
                throw new InvalidOperationException(
                    $"Checklist giấy tờ chưa đủ: {string.Join(" | ", problems)}");
        }

        var history = c.TransitionTo(to, note, byUserId, closeReason, source);
        db.BusinessRegistrationCaseStatusHistories.Add(history);
        await db.SaveChangesAsync(ct);
        await TryAudit(a => a.LogUpdateAsync(AuditableEntityType.BusinessRegistrationCase, c.Id,
            $"status={history.FromStatus}", $"status={to}", $"BRC:{c.Id}", ct));
        return c;
    }

    // ── OCR CCCD (FR-02/FR-03 — extract only, KHÔNG auto-verify) ───────────

    public async Task<bool> RunCccdOcrAsync(Guid docId, CancellationToken ct)
    {
        if (ocrAssist is null) return false;
        var d = await RequireDoc(docId, ct);
        if (!d.DocKind.StartsWith("cccd_", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Doc kind '{d.DocKind}' không phải CCCD.");

        // BR-8 fix: R2Key KHÔNG phải URL — fetch bytes qua IR2StorageService rồi
        // gửi ImageBase64 (kênh ImageUrl của OcrAssist yêu cầu AllowedUrlHost — không dùng được).
        if (r2Storage is null) { logger.LogWarning("OCR CCCD skip — IR2StorageService chưa inject."); return false; }
        var bytes = await r2Storage.GetObjectBytesAsync(d.R2Key, ct);
        if (bytes is null || bytes.Length == 0)
        {
            logger.LogWarning("OCR CCCD: không tải được object {Key} từ R2", d.R2Key);
            return false;
        }
        var contentType = d.R2Key.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png"
            : d.R2Key.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) ? "image/webp"
            : "image/jpeg";

        var response = await ocrAssist.AssistAsync(
            new OcrAssistRequest(OcrAssistKind.Cccd,
                ImageBase64: Convert.ToBase64String(bytes), ImageContentType: contentType), ct);
        if (response.Provider == "none")
        {
            logger.LogWarning("OCR CCCD unavailable for doc {DocId}: {Warning}", docId, response.Warning);
            return false;
        }

        var extracted = JsonSerializer.Serialize(new
        {
            fullName = response.Name,
            cccdNumber = response.CccdNumber,
            dob = response.DateOfBirth,
            issueDate = response.IssueDate,
            issuePlace = response.IssuePlace,
            address = response.Address
        });
        d.SetExtraction(extracted);
        await db.SaveChangesAsync(ct);
        return true;
    }

    // ── Mail alias per provider (SRS §3.10 — SystemSetting BizReg.MailIngest.*) ──

    private async Task<string> BuildMailAliasAsync(Guid caseId, CancellationToken ct)
    {
        var provider = (await GetSettingAsync("BizReg.MailIngest.Provider", ct))?.Trim().ToLowerInvariant() ?? "gmail";
        var id8 = caseId.ToString("N")[..8];
        return provider switch
        {
            "brevo" => $"brc-{id8}@{await GetSettingAsync("BizReg.MailIngest.Brevo.Domain", ct) ?? "hs.local"}",
            "cloudflare" => $"brc-{id8}@{await GetSettingAsync("BizReg.MailIngest.Cloudflare.Domain", ct) ?? "hx.local"}",
            _ => await GmailAliasAsync(id8, ct)
        };
    }

    private async Task<string> GmailAliasAsync(string id8, CancellationToken ct)
    {
        var user = await GetSettingAsync("BizReg.MailIngest.Gmail.User", ct) ?? "dkkd.vanan@gmail.com";
        var at = user.IndexOf('@');
        return at > 0 ? $"{user[..at]}+brc{id8}{user[at..]}" : $"dkkd.vanan+brc{id8}@gmail.com";
    }

    private async Task<string?> GetSettingAsync(string key, CancellationToken ct)
        => (await db.SystemSettings.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == key, ct))?.Value;

    // ── Helpers ────────────────────────────────────────────────────────────

    private async Task<BusinessRegistrationCase> RequireCase(Guid caseId, CancellationToken ct)
        => await Cases.FirstOrDefaultAsync(c => c.Id == caseId && !c.IsDeleted, ct)
            ?? throw new KeyNotFoundException($"Case {caseId} không tồn tại.");

    private async Task<CaseDocument> RequireDoc(Guid docId, CancellationToken ct)
        => await db.BusinessRegistrationCaseDocuments.IgnoreQueryFilters()
            .FirstOrDefaultAsync(d => d.Id == docId && !d.IsDeleted, ct)
            ?? throw new KeyNotFoundException($"Document {docId} không tồn tại.");

    private IQueryable<CaseMember> MembersOf(Guid caseId)
        => db.BusinessRegistrationCaseMembers.IgnoreQueryFilters()
            .Where(m => m.CaseId == caseId && !m.IsDeleted);

    private IQueryable<CaseDocument> DocsOf(Guid caseId)
        => db.BusinessRegistrationCaseDocuments.IgnoreQueryFilters()
            .Where(d => d.CaseId == caseId && !d.IsDeleted);

    /// <summary>AuditTrail toggle-dependent (audit C1) — ghi best-effort, lỗi không chặn flow.</summary>
    private async Task TryAudit(Func<IAuditTrailService, Task> write)
    {
        if (auditTrail is null) return;
        try { await write(auditTrail); }
        catch (Exception ex) { logger.LogWarning(ex, "AuditTrail write failed (non-blocking)"); }
    }
}
