using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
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
    IVanAnDbContext db) : ControllerBase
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
        return Ok(new { @case = c, members, docs, history });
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
        bool IsLegalRepresentative, bool IsBeneficialOwner);

    [HttpPost("cases/{id:guid}/members")]
    public async Task<IActionResult> AddMember(Guid id, [FromBody] MemberRequest req, CancellationToken ct)
        => Ok(await cases.AddMemberAsync(id, req.FullName, req.CccdNumber, req.Address,
            req.CapitalShare, req.SharePercent, req.IsLegalRepresentative, req.IsBeneficialOwner, ct));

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
}
