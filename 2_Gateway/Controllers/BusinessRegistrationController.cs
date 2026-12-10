using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.BusinessRegistration;
using VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate;
using CaseStatus = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.CaseStatus;
using CaseKind = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.CaseKind;
using LegalForm = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.LegalForm;
using SubmissionMode = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.SubmissionMode;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// BR-2 (SRS v1.0 §3.9): Business Registration intake API — sysadmin console.
/// SystemAdmin Bearer. Pseudo-tenant cases → service query IgnoreQueryFilters.
/// </summary>
[ApiController]
[Route("api/v1/business-registration")]
[Authorize(Policy = "SystemAdmin", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
public class BusinessRegistrationController(
    IRegistrationCaseService cases,
    RegistrationProcedureRegistry registry,
    VsicCatalog vsic,
    DossierPackService pack,
    RegistrationMailIngestService ingest,
    PostIssuanceService post,
    IVanAnDbContext db,
    IR2StorageService r2Storage) : ControllerBase
{
    // ── Cases ──────────────────────────────────────────────────────────────

    [HttpGet("cases")]
    public async Task<IActionResult> ListCases(
        [FromQuery] CaseStatus? status, [FromQuery] CaseKind? kind,
        [FromQuery] string? q, [FromQuery] int page = 1, [FromQuery] int pageSize = 25,
        CancellationToken ct = default)
        => Ok(await cases.ListCasesAsync(status, kind, q, page, pageSize, ct));

    public sealed record CreateCaseRequest(CaseKind Kind, LegalForm Form,
        SubmissionMode SubmissionMode, Guid? LinkedTenantId);

    [HttpPost("cases")]
    public async Task<IActionResult> CreateCase([FromBody] CreateCaseRequest req, CancellationToken ct)
    {
        var c = await cases.CreateCaseAsync(req.Kind, req.Form, req.SubmissionMode,
            req.LinkedTenantId, User.Identity?.Name, ct);
        return CreatedAtAction(nameof(GetCase), new { id = c.Id }, c);
    }

    [HttpGet("cases/{id:guid}")]
    public async Task<IActionResult> GetCase(Guid id, CancellationToken ct)
    {
        var c = await cases.GetCaseAsync(id, ct);
        if (c is null) return NotFound();
        var members = await db.BusinessRegistrationCaseMembers.IgnoreQueryFilters()
            .Where(m => m.CaseId == id && !m.IsDeleted).ToListAsync(ct);
        var docs = await db.BusinessRegistrationCaseDocuments.IgnoreQueryFilters()
            .Where(d => d.CaseId == id && !d.IsDeleted).ToListAsync(ct);
        var history = await db.BusinessRegistrationCaseStatusHistories.IgnoreQueryFilters()
            .Where(h => h.CaseId == id).OrderByDescending(h => h.At).Take(50).ToListAsync(ct);
        // BR-8: kèm presigned URL (120') để console preview giấy tờ không cần tải thủ công.
        var docDtos = docs.Select(d => new
        {
            d.Id, d.CaseId, d.DocKind, d.R2Key, d.ExtractedJson,
            d.VerifiedByAdmin, d.VerifiedBy, d.VerifiedAt,
            url = r2Storage.GetPresignedDownloadUrl(d.R2Key, 120)
        });
        return Ok(new { @case = c, members, docs = docDtos, history });
    }

    public sealed record UpdateProfileRequest(string ProfileJson);

    [HttpPatch("cases/{id:guid}/profile")]
    public async Task<IActionResult> UpdateProfile(Guid id, [FromBody] UpdateProfileRequest req, CancellationToken ct)
    {
        var errors = await cases.UpdateProfileAsync(id, req.ProfileJson, ct);
        return errors.Count > 0 ? UnprocessableEntity(new { errors }) : NoContent();
    }

    [HttpGet("cases/{id:guid}/validation")]
    public async Task<IActionResult> Validate(Guid id, CancellationToken ct)
        => Ok(new { errors = await cases.ValidateCaseAsync(id, ct) });

    // ── Members ────────────────────────────────────────────────────────────

    public sealed record MemberRequest(string FullName, string? CccdNumber, string? Address,
        decimal? CapitalShare, decimal? SharePercent,
        bool IsLegalRepresentative, bool IsBeneficialOwner,
        DateTime? DateOfBirth = null, string? Gender = null, string? Phone = null,
        string? Email = null, string? Ward = null, string? City = null)
    {
        public CaseMemberInput ToInput() => new(FullName, CccdNumber, Address, CapitalShare,
            SharePercent, IsLegalRepresentative, IsBeneficialOwner,
            DateOfBirth, Gender, Phone, Email, Ward, City);
    }

    [HttpPost("cases/{id:guid}/members")]
    public async Task<IActionResult> AddMember(Guid id, [FromBody] MemberRequest req, CancellationToken ct)
        => Ok(await cases.AddMemberAsync(id, req.ToInput(), ct));

    // BR-8 fix: sửa member (UI trước đây chỉ có Thêm/Xóa — user phải xóa-nhập lại).
    [HttpPatch("cases/{id:guid}/members/{memberId:guid}")]
    public async Task<IActionResult> UpdateMember(Guid id, Guid memberId, [FromBody] MemberRequest req, CancellationToken ct)
        => Ok(await cases.UpdateMemberAsync(id, memberId, req.ToInput(), ct));

    [HttpDelete("cases/{id:guid}/members/{memberId:guid}")]
    public async Task<IActionResult> RemoveMember(Guid id, Guid memberId, CancellationToken ct)
    {
        await cases.RemoveMemberAsync(id, memberId, ct);
        return NoContent();
    }

    // ── Documents ──────────────────────────────────────────────────────────

    public sealed record AttachDocRequest(string DocKind, string R2Key);
    public sealed record VerifyDocRequest(bool Verified);

    [HttpPost("cases/{id:guid}/docs")]
    public async Task<IActionResult> AttachDoc(Guid id, [FromBody] AttachDocRequest req, CancellationToken ct)
        => Ok(await cases.AttachDocumentAsync(id, req.DocKind, req.R2Key, ct));

    [HttpPost("cases/{id:guid}/docs/{docId:guid}/verify")]
    public async Task<IActionResult> VerifyDoc(Guid id, Guid docId, [FromBody] VerifyDocRequest req, CancellationToken ct)
    {
        var userId = GetUserId();
        if (req.Verified)
        {
            if (userId is null) return Unauthorized(new { error = "Không xác định user." });
            await cases.VerifyDocumentAsync(docId, userId.Value, ct);
        }
        else
        {
            await cases.UnverifyDocumentAsync(docId, ct);
        }
        return NoContent();
    }

    /// <summary>FR-02: OCR CCCD → ExtractedJson (KHÔNG auto-verify — human review FR-03).</summary>
    [HttpPost("cases/{id:guid}/docs/{docId:guid}/ocr")]
    public async Task<IActionResult> RunOcr(Guid id, Guid docId, CancellationToken ct)
    {
        var ok = await cases.RunCccdOcrAsync(docId, ct);
        return ok ? Ok(new { extracted = true })
                  : StatusCode(StatusCodes.Status503ServiceUnavailable,
                      new { error = "OCR không khả dụng hoặc không trích xuất được." });
    }

    // ── Transitions ────────────────────────────────────────────────────────

    public sealed record TransitionRequest(CaseStatus ToStatus, string? Note, string? CloseReason);

    [HttpPost("cases/{id:guid}/transition")]
    public async Task<IActionResult> Transition(Guid id, [FromBody] TransitionRequest req, CancellationToken ct)
    {
        try
        {
            var c = await cases.TransitionAsync(id, req.ToStatus, req.Note,
                GetUserId(), req.CloseReason, "manual", ct);
            return Ok(new { status = c.Status });
        }
        catch (InvalidOperationException ex)
        {
            return UnprocessableEntity(new { error = ex.Message });
        }
    }

    // ── Reference data ─────────────────────────────────────────────────────

    [HttpGet("vsic")]
    public IActionResult SearchVsic([FromQuery] string? q, [FromQuery] int take = 50)
        => Ok(vsic.Search(q, take));

    [HttpGet("procedures")]
    public IActionResult Procedures()
        => Ok(registry.All);

    /// <summary>BR-8: schema field cho profile form có cấu trúc — thay JSON thô.</summary>
    [HttpGet("profile-schema")]
    public IActionResult ProfileSchema([FromQuery] CaseKind kind, [FromQuery] LegalForm form)
        => Ok(BizRegProfileSchema.For(kind, form));

    /// <summary>BR-9: canonical JSON cho portal autofill (bookmarklet/extension client-side).</summary>
    [HttpGet("cases/{id:guid}/portal-export")]
    public async Task<IActionResult> PortalExport(Guid id, CancellationToken ct)
    {
        var c = await cases.GetCaseAsync(id, ct);
        if (c is null) return NotFound();
        var profile = CaseProfileData.TryParse(c.ProfileJson) ?? new CaseProfileData();
        var members = await db.BusinessRegistrationCaseMembers.IgnoreQueryFilters()
            .Where(m => m.CaseId == id && !m.IsDeleted).ToListAsync(ct);
        var docs = await db.BusinessRegistrationCaseDocuments.IgnoreQueryFilters()
            .Where(d => d.CaseId == id && !d.IsDeleted).ToListAsync(ct);
        return Ok(PortalExportBuilder.Build(c, profile, members, docs,
            k => r2Storage.GetPresignedDownloadUrl(k, 120)));
    }

    [HttpGet("cases/{id:guid}/submission-guide")]
    public async Task<IActionResult> SubmissionGuide(Guid id, CancellationToken ct)
    {
        var c = await cases.GetCaseAsync(id, ct);
        if (c is null) return NotFound();
        var strategy = registry.ResolveForCase(c);
        return strategy is null
            ? UnprocessableEntity(new { error = "Không có strategy cho loại case này." })
            : Ok(new { markdown = strategy.BuildSubmissionGuide(c) });
    }

    // ── Dossier pack (BR-3) ────────────────────────────────────────────────

    /// <summary>FR-06: sinh pack mới — fail-fast khi profile invalid / thiếu params.</summary>
    [HttpPost("cases/{id:guid}/generate-pack")]
    public async Task<IActionResult> GeneratePack(Guid id, CancellationToken ct)
    {
        try
        {
            var docs = await pack.GeneratePackAsync(id, GetUserId(), ct);
            return Ok(new { docs = docs.Select(d => new { d.Id, d.Title, d.TemplateVersion, d.GeneratedAt, d.SourceRef }) });
        }
        catch (InvalidOperationException ex)
        {
            return UnprocessableEntity(new { error = ex.Message });
        }
    }

    [HttpGet("cases/{id:guid}/pack")]
    public async Task<IActionResult> ListPack(Guid id, CancellationToken ct)
    {
        var docs = await pack.ListPackAsync(id, ct);
        var result = new List<object>();
        foreach (var d in docs)
        {
            var code = await pack.TemplateCodeOfAsync(d.Id, ct);
            result.Add(new
            {
                d.Id, d.Title, code, d.TemplateVersion, d.GeneratedAt, d.SourceRef,
                pendingLegalReview = code != null && BizRegTemplateCatalog.IsPendingLegalReview(code)
            });
        }
        return Ok(result);
    }

    /// <summary>FR-07: trang in A4 — watermark "CHƯA REVIEW PHÁP CHẾ" khi mẫu chưa duyệt.</summary>
    [HttpGet("cases/{id:guid}/pack/{docId:guid}/print")]
    public async Task<IActionResult> PrintDoc(Guid id, Guid docId, CancellationToken ct)
    {
        var doc = await pack.GetPackDocumentAsync(id, docId, ct);
        if (doc is null) return NotFound();
        var code = await pack.TemplateCodeOfAsync(docId, ct);
        var watermark = code != null && BizRegTemplateCatalog.IsPendingLegalReview(code)
            ? "CHƯA REVIEW PHÁP CHẾ" : null;
        return Content(MiniMarkdownRenderer.RenderPrintPage(doc.Title, doc.RenderedMarkdown, watermark),
            "text/html; charset=utf-8");
    }

    /// <summary>Ma trận transition hợp lệ từ trạng thái hiện tại — console render nút.</summary>
    [HttpGet("cases/{id:guid}/allowed-transitions")]
    public async Task<IActionResult> AllowedTransitions(Guid id, CancellationToken ct)
    {
        var c = await cases.GetCaseAsync(id, ct);
        if (c is null) return NotFound();
        var allowed = Enum.GetValues<CaseStatus>().Where(s => c.CanTransitionTo(s)).Select(s => s.ToString());
        return Ok(new { status = c.Status.ToString(), allowed });
    }

    /// <summary>FR-08: in submission guide (cơ quan nộp + checklist + alias).</summary>
    [HttpGet("cases/{id:guid}/submission-guide/print")]
    public async Task<IActionResult> PrintGuide(Guid id, CancellationToken ct)
    {
        var c = await cases.GetCaseAsync(id, ct);
        if (c is null) return NotFound();
        var strategy = registry.ResolveForCase(c);
        if (strategy is null) return UnprocessableEntity(new { error = "Không có strategy cho loại case này." });
        return Content(MiniMarkdownRenderer.RenderPrintPage("Hướng dẫn nộp hồ sơ",
            strategy.BuildSubmissionGuide(c), watermark: null), "text/html; charset=utf-8");
    }

    /// <summary>Seed mẫu platform (idempotent) — chạy tay khi cập nhật biểu mẫu.</summary>
    [HttpPost("templates/seed")]
    public async Task<IActionResult> SeedTemplates(CancellationToken ct)
        => Ok(new { added = await BizRegTemplateCatalog.EnsureSeededAsync(db, ct) });

    private Guid? GetUserId()
    {
        var sub = User.FindFirst("sub")?.Value ?? User.FindFirst("uid")?.Value;
        return Guid.TryParse(sub, out var g) ? g : null;
    }

    // ── BR-5: Mail ingest ──────────────────────────────────────────────────

    /// <summary>
    /// Inbound webhook — brevo/cloudflare worker POST .eml vào đây.
    /// AllowAnonymous + secret token trong query (?token=) vì providers không ký payload.
    /// Token lưu SystemSetting BizReg.MailIngest.WebhookToken — chưa set → 404.
    /// Body: raw .eml (message/rfc822) hoặc JSON { "rawEmail": "..." } (brevo).
    /// </summary>
    [AllowAnonymous]
    [HttpPost("mail-inbound")]
    public async Task<IActionResult> MailInbound([FromQuery] string? token,
        [FromQuery] string? source, CancellationToken ct)
    {
        var expected = (await db.SystemSettings.IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.Key == "BizReg.MailIngest.WebhookToken", ct))?.Value;
        if (string.IsNullOrWhiteSpace(expected) || token != expected)
            return NotFound(); // closed by default — không lộ surface

        byte[] raw;
        if (Request.ContentType?.StartsWith("application/json") == true)
        {
            using var doc = await JsonDocument.ParseAsync(Request.Body, cancellationToken: ct);
            if (!doc.RootElement.TryGetProperty("rawEmail", out var rawEl)
                && !doc.RootElement.TryGetProperty("RawEmail", out rawEl))
                return BadRequest(new { error = "JSON payload thiếu trường rawEmail." });
            var rawText = rawEl.GetString();
            if (string.IsNullOrWhiteSpace(rawText))
                return BadRequest(new { error = "rawEmail rỗng." });
            raw = System.Text.Encoding.UTF8.GetBytes(rawText);
        }
        else
        {
            using var ms = new MemoryStream();
            await Request.Body.CopyToAsync(ms, ct);
            raw = ms.ToArray();
        }
        if (raw.Length == 0) return BadRequest(new { error = "Body rỗng." });

        var mail = await ingest.ProcessAsync(new RawMail(null, raw, DateTime.UtcNow,
            string.IsNullOrWhiteSpace(source) ? "webhook" : source!), ct);
        return mail is null
            ? Ok(new { deduped = true })
            : Ok(new { deduped = false, mail.Id, mail.CaseId, mail.Classification });
    }

    /// <summary>Mail đã gán vào case (Mails tab).</summary>
    [HttpGet("cases/{id:guid}/mails")]
    public async Task<IActionResult> ListMails(Guid id, CancellationToken ct)
        => Ok(await ingest.ListForCaseAsync(id, ct));

    /// <summary>Hàng đợi unmatched — sysadmin gán case tay.</summary>
    [HttpGet("mails/unmatched")]
    public async Task<IActionResult> UnmatchedMails(CancellationToken ct)
        => Ok(await ingest.ListUnmatchedAsync(ct));

    /// <summary>Đếm mail Pending theo case — badge notification trên case list.</summary>
    [HttpGet("mails/pending-summary")]
    public async Task<IActionResult> PendingSummary(CancellationToken ct)
        => Ok(await ingest.PendingSummaryAsync(ct));

    /// <summary>Gán case cho mail unmatched.</summary>
    [HttpPost("mails/{mailId:guid}/assign")]
    public async Task<IActionResult> AssignMail(Guid mailId, [FromBody] JsonElement body, CancellationToken ct)
    {
        if (!body.TryGetProperty("caseId", out var el) || !Guid.TryParse(el.GetString(), out var caseId))
            return BadRequest(new { error = "Body cần { caseId }." });
        return Ok(await ingest.AssignCaseAsync(mailId, caseId, ct));
    }

    /// <summary>Sysadmin xác nhận suggestion → transition với Source="mail:{mailId}".</summary>
    [HttpPost("mails/{mailId:guid}/apply")]
    public async Task<IActionResult> ApplyMail(Guid mailId, [FromBody] JsonElement body, CancellationToken ct)
    {
        if (!body.TryGetProperty("status", out var el)
            || !Enum.TryParse<CaseStatus>(el.GetString(), true, out var status))
            return BadRequest(new { error = "Body cần { status } hợp lệ." });
        var kase = await ingest.ApplySuggestionAsync(mailId, status, GetUserId() ?? Guid.Empty, ct);
        return Ok(new { kase.Id, kase.Status });
    }

    /// <summary>Bỏ qua suggestion.</summary>
    [HttpPost("mails/{mailId:guid}/dismiss")]
    public async Task<IActionResult> DismissMail(Guid mailId, CancellationToken ct)
    {
        await ingest.DismissSuggestionAsync(mailId, ct);
        return NoContent();
    }

    // ── BR-6: Amendment + post-issuance ───────────────────────────────────

    /// <summary>Prefill profile amendment từ tenant hiện có.</summary>
    [HttpPost("cases/{id:guid}/prefill")]
    public async Task<IActionResult> Prefill(Guid id, CancellationToken ct)
        => Ok(await post.PrefillFromTenantAsync(id, ct));

    /// <summary>Ghi nhận GCN/MST — OwnerSubmitted → Issued.</summary>
    [HttpPost("cases/{id:guid}/issued")]
    public async Task<IActionResult> RecordIssuance(Guid id, [FromBody] JsonElement body, CancellationToken ct)
    {
        if (!body.TryGetProperty("taxCode", out var el) || string.IsNullOrWhiteSpace(el.GetString()))
            return BadRequest(new { error = "Body cần { taxCode }." });
        var gcnUrl = body.TryGetProperty("gcnUrl", out var g) ? g.GetString() : null;
        var kase = await post.RecordIssuanceAsync(id, el.GetString()!, gcnUrl,
            GetUserId() ?? Guid.Empty, ct);
        return Ok(new { kase.Id, kase.Status, kase.IssuedTaxCode });
    }

    /// <summary>Tạo tenant từ case Issued (OnboardUnverified→Verify→Link).</summary>
    [HttpPost("cases/{id:guid}/provision-tenant")]
    public async Task<IActionResult> ProvisionTenant(Guid id, CancellationToken ct)
        => Ok(new { tenantId = await post.ProvisionTenantAsync(id, GetUserId() ?? Guid.Empty, ct) });

    /// <summary>Link tenant có sẵn (HKD unregistered Case B).</summary>
    [HttpPost("cases/{id:guid}/link-tenant")]
    public async Task<IActionResult> LinkTenant(Guid id, [FromBody] JsonElement body, CancellationToken ct)
    {
        if (!body.TryGetProperty("tenantId", out var el) || !Guid.TryParse(el.GetString(), out var tid))
            return BadRequest(new { error = "Body cần { tenantId }." });
        var kase = await post.LinkExistingTenantAsync(id, tid, ct);
        return Ok(new { kase.Id, kase.LinkedTenantId });
    }

    /// <summary>Sync Tenant.Settings/name sau amendment Issued.</summary>
    [HttpPost("cases/{id:guid}/sync-tenant")]
    public async Task<IActionResult> SyncTenant(Guid id, [FromBody] JsonElement? body, CancellationToken ct)
    {
        string? tax = null;
        if (body is { ValueKind: JsonValueKind.Object } b
            && b.TryGetProperty("taxCode", out var el))
            tax = el.GetString();
        await post.SyncTenantFromCaseAsync(id, tax, ct);
        return NoContent();
    }

    /// <summary>Checklist hậu kiểm (items + done).</summary>
    [HttpGet("cases/{id:guid}/post-issue-checklist")]
    public async Task<IActionResult> GetChecklist(Guid id, CancellationToken ct)
    {
        var kase = await cases.GetCaseAsync(id, ct);
        if (kase is null) return NotFound();
        var items = await post.GetChecklistAsync(id, ct);
        return Ok(new { items, done = kase.ChecklistDone });
    }

    /// <summary>Tick 1 item hậu kiểm.</summary>
    [HttpPost("cases/{id:guid}/checklist/done")]
    public async Task<IActionResult> ChecklistDone(Guid id, [FromBody] JsonElement body, CancellationToken ct)
    {
        if (!body.TryGetProperty("item", out var el) || string.IsNullOrWhiteSpace(el.GetString()))
            return BadRequest(new { error = "Body cần { item }." });
        await post.CompleteChecklistItemAsync(id, el.GetString()!, ct);
        return NoContent();
    }

    /// <summary>Hoàn tất case — Issued → Completed khi đủ checklist.</summary>
    [HttpPost("cases/{id:guid}/complete")]
    public async Task<IActionResult> Complete(Guid id, CancellationToken ct)
    {
        var kase = await post.CompleteCaseAsync(id, GetUserId() ?? Guid.Empty, ct);
        return Ok(new { kase.Id, kase.Status });
    }
}
