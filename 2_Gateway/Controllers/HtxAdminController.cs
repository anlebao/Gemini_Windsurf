using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.CoreHub.Services.Cooperative;
using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;

namespace VanAn.Gateway.Controllers
{
    /// <summary>
    /// Cooperative Economic Engine CE-1.1 (2026-12-20): admin endpoints cho sổ vốn góp +
    /// nhiệm kỳ/chức danh quản trị + point-in-time membership lookup (Luật HTX 2023 Đ62, Đ74–Đ75).
    /// SystemAdmin-only — pilot-mode: platform admin ghi sổ hộ HTX (nhất quán Luồng 2 MembershipAdmin).
    /// Dữ liệu ghi PG (Gateway source of truth) — KHÔNG custodial (tiền chạy ngoài hệ thống).
    /// </summary>
    [ApiController]
    [Route("api/admin/htx")]
    [Authorize(Roles = "SystemAdmin")]
    public class HtxAdminController(
        ICoopCapitalLedgerService capitalLedger,
        ICoopGovernanceService governanceService,
        IMembershipStatusLookup membershipLookup,
        ILogger<HtxAdminController> logger) : ControllerBase
    {
        // ── Capital ledger (Đ74–Đ75) ────────────────────────────────────────

        /// <summary>Sổ chi tiết vốn góp — lọc member + asOf (effective-dated).</summary>
        [HttpGet("capital")]
        public async Task<IActionResult> ListCapitalEntries(
            [FromQuery] Guid htxTenantId, [FromQuery] Guid? memberId = null, [FromQuery] DateTime? asOf = null)
        {
            if (htxTenantId == Guid.Empty)
                return BadRequest(new { error = "htxTenantId is required." });
            var entries = await capitalLedger.ListEntriesAsync(htxTenantId, memberId, asOf, HttpContext.RequestAborted);
            return Ok(entries);
        }

        /// <summary>Tổng vốn góp per member của HTX tại asOf.</summary>
        [HttpGet("capital/summary")]
        public async Task<IActionResult> CapitalSummary([FromQuery] Guid htxTenantId, [FromQuery] DateTime? asOf = null)
        {
            if (htxTenantId == Guid.Empty)
                return BadRequest(new { error = "htxTenantId is required." });
            var summary = await capitalLedger.SummarizeAsync(htxTenantId, asOf, HttpContext.RequestAborted);
            return Ok(summary);
        }

        /// <summary>Ghi bút toán vốn góp (Contribution/Return/Adjustment). Trả entry + warnings Đ74.1.</summary>
        [HttpPost("capital")]
        public async Task<IActionResult> RecordCapitalEntry([FromBody] RecordCapitalEntryRequest request)
        {
            if (!Enum.TryParse<CoopCapitalEntryKind>(request.Kind, ignoreCase: true, out var kind))
                return BadRequest(new { error = $"Invalid Kind: {request.Kind}. Hợp lệ: Contribution, Return, Adjustment." });
            if (!Enum.TryParse<CoopAssetType>(request.AssetType, ignoreCase: true, out var assetType))
                return BadRequest(new { error = $"Invalid AssetType: {request.AssetType}. Hợp lệ: Cash, InKind, IntellectualProperty, Other." });
            var adminId = GetAdminUserId();

            try
            {
                var result = await capitalLedger.RecordAsync(
                    request.HtxTenantId, request.MemberId, kind, request.Amount, assetType,
                    request.EffectiveAt, adminId, request.CertificateRef, request.Note,
                    HttpContext.RequestAborted);
                return Ok(result);
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { error = ex.Message });
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { error = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { error = ex.Message });
            }
        }

        // ── Governance terms + positions (Đ62) ──────────────────────────────

        [HttpGet("governance/terms")]
        public async Task<IActionResult> ListTerms([FromQuery] Guid htxTenantId)
        {
            if (htxTenantId == Guid.Empty)
                return BadRequest(new { error = "htxTenantId is required." });
            return Ok(await governanceService.ListTermsAsync(htxTenantId, HttpContext.RequestAborted));
        }

        [HttpPost("governance/terms")]
        public async Task<IActionResult> CreateTerm([FromBody] CreateTermRequest request)
        {
            try
            {
                var termId = await governanceService.CreateTermAsync(
                    request.HtxTenantId, request.Name, request.StartDate, request.EndDate,
                    request.ResolutionRef, HttpContext.RequestAborted);
                return Ok(new { termId });
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { error = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { error = ex.Message });
            }
        }

        [HttpPost("governance/terms/{termId:guid}/close")]
        public async Task<IActionResult> CloseTerm(Guid termId, [FromBody] CloseTermRequest? request)
        {
            try
            {
                await governanceService.CloseTermAsync(termId, request?.ResolutionRef, HttpContext.RequestAborted);
                return Ok(new { closed = true, termId });
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { error = ex.Message });
            }
        }

        [HttpGet("governance/positions")]
        public async Task<IActionResult> ListPositions([FromQuery] Guid htxTenantId, [FromQuery] Guid? termId = null)
        {
            if (htxTenantId == Guid.Empty)
                return BadRequest(new { error = "htxTenantId is required." });
            return Ok(await governanceService.ListRosterAsync(htxTenantId, termId, HttpContext.RequestAborted));
        }

        /// <summary>Bổ nhiệm chức danh — Đ62 validation ở service (external-only-Director, OfficialMember, kiêm nhiệm).</summary>
        [HttpPost("governance/positions")]
        public async Task<IActionResult> Appoint([FromBody] AppointPositionRequest request)
        {
            if (!Enum.TryParse<CoopGovernanceRole>(request.Role, ignoreCase: true, out var role))
                return BadRequest(new { error = $"Invalid Role: {request.Role}. Hợp lệ: Chairperson, BoardMember, Director, Controller." });
            var adminId = GetAdminUserId();

            try
            {
                var result = await governanceService.AppointAsync(
                    request.HtxTenantId, request.TermId, role, request.MemberId, request.ExternalName,
                    request.AppointedAt, adminId, HttpContext.RequestAborted);
                return Ok(result);
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { error = ex.Message });
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { error = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { error = ex.Message });
            }
        }

        [HttpPost("governance/positions/{positionId:guid}/end")]
        public async Task<IActionResult> EndPosition(Guid positionId, [FromBody] EndPositionRequest? request)
        {
            try
            {
                await governanceService.EndPositionAsync(positionId, request?.EndedAt, request?.Reason, HttpContext.RequestAborted);
                return Ok(new { ended = true, positionId });
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { error = ex.Message });
            }
        }

        // ── Point-in-time membership lookup (Đ4.1 — dependency classifier CE-2.1) ──

        /// <summary>Party có phải thành viên chính thức của HTX tại thời điểm `at` không.</summary>
        [HttpGet("membership/lookup")]
        public async Task<IActionResult> MembershipLookup(
            [FromQuery] Guid htxTenantId,
            [FromQuery] DateTime at,
            [FromQuery] Guid? memberCustomerId = null,
            [FromQuery] Guid? memberTenantId = null)
        {
            if (htxTenantId == Guid.Empty)
                return BadRequest(new { error = "htxTenantId is required." });
            if (at == default)
                return BadRequest(new { error = "at is required." });

            var snapshot = await membershipLookup.FindMembershipAtAsync(
                htxTenantId, memberCustomerId, memberTenantId, at, HttpContext.RequestAborted);
            if (snapshot is null)
                return Ok(new { found = false });
            return Ok(new
            {
                found = true,
                memberId = snapshot.MemberId,
                membershipType = snapshot.MembershipType.ToString(),
                isOfficial = snapshot.MembershipType == VanAn.Shared.Domain.Aggregates.MembershipAggregate.MembershipType.OfficialMember,
                effectiveAt = snapshot.EffectiveAt,
                terminatedAt = snapshot.TerminatedAt
            });
        }

        private Guid GetAdminUserId()
        {
            var claim = User.FindFirst("sub")?.Value
                ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            return Guid.TryParse(claim, out var userId) ? userId : Guid.Empty;
        }
    }

    // ── Request DTOs ─────────────────────────────────────────────────────────

    public sealed record RecordCapitalEntryRequest(
        Guid HtxTenantId,
        Guid MemberId,
        string Kind,
        decimal Amount,
        string AssetType,
        DateTime EffectiveAt,
        string? CertificateRef,
        string? Note);

    public sealed record CreateTermRequest(
        Guid HtxTenantId,
        string Name,
        DateTime StartDate,
        DateTime? EndDate,
        string? ResolutionRef);

    public sealed record CloseTermRequest(string? ResolutionRef);

    public sealed record AppointPositionRequest(
        Guid HtxTenantId,
        Guid TermId,
        string Role,
        Guid? MemberId,
        string? ExternalName,
        DateTime AppointedAt);

    public sealed record EndPositionRequest(DateTime? EndedAt, string? Reason);
}
