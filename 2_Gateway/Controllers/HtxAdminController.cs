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
        IDistributionResolutionService resolutionService,
        ITransactionClassifier transactionClassifier,
        IPatronageService patronageService,
        IHtxFundService fundService,
        ICoopRevenueCostService revenueCostService,
        ICoopDistributionService distributionService,
        VanAn.CoreHub.Services.Documents.DocumentTemplateService documentService,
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

        // ── Distribution resolutions + charter config (CE-1.2 — Đ59.7/Đ61.3/Đ61.6/Đ86) ──

        /// <summary>Danh sách nghị quyết phân phối của HTX (mọi status, mới nhất trước).</summary>
        [HttpGet("resolutions")]
        public async Task<IActionResult> ListResolutions([FromQuery] Guid htxTenantId)
        {
            if (htxTenantId == Guid.Empty)
                return BadRequest(new { error = "htxTenantId is required." });
            return Ok(await resolutionService.ListAsync(htxTenantId, HttpContext.RequestAborted));
        }

        /// <summary>Resolution Approved của kỳ (input CE-3). 404 → { found:false } khi chưa có.</summary>
        [HttpGet("resolutions/approved")]
        public async Task<IActionResult> GetApprovedResolution([FromQuery] Guid htxTenantId, [FromQuery] string period)
        {
            if (htxTenantId == Guid.Empty)
                return BadRequest(new { error = "htxTenantId is required." });
            if (string.IsNullOrWhiteSpace(period))
                return BadRequest(new { error = "period is required." });
            var r = await resolutionService.GetByPeriodAsync(htxTenantId, period, HttpContext.RequestAborted);
            return r is null ? Ok(new { found = false }) : Ok(r);
        }

        /// <summary>Tạo draft nghị quyết — idempotent per (HTX, Period): còn Draft → trả draft hiện có.</summary>
        [HttpPost("resolutions")]
        public async Task<IActionResult> CreateResolutionDraft([FromBody] CreateResolutionDraftRequest request)
        {
            if (request.HtxTenantId == Guid.Empty)
                return BadRequest(new { error = "HtxTenantId is required." });
            var adminId = GetAdminUserId();

            try
            {
                var dto = await resolutionService.CreateDraftAsync(
                    request.HtxTenantId, request.Period, request.TotalDistributable,
                    request.FundAllocationPct, request.OtherFundPct,
                    request.PatronagePoolPct, request.CapitalPoolPct,
                    request.ResolutionRef, request.EffectiveDate,
                    request.QuorumPct, request.ApprovalPct, request.MinutesRef,
                    adminId, HttpContext.RequestAborted);
                return Ok(dto);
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

        /// <summary>Validate draft — WARN-not-block (Đ86.3a ≥51% · Đ59.7 · Đ61.3 · Đ61.6 evidence).</summary>
        [HttpGet("resolutions/{resolutionId:guid}/validation")]
        public async Task<IActionResult> ValidateResolution(Guid resolutionId)
        {
            try
            {
                return Ok(await resolutionService.ValidateAsync(resolutionId, HttpContext.RequestAborted));
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { error = ex.Message });
            }
        }

        /// <summary>Draft → Approved. Block nếu kỳ đã có Approved khác; maker=checker → warn.</summary>
        [HttpPost("resolutions/{resolutionId:guid}/approve")]
        public async Task<IActionResult> ApproveResolution(Guid resolutionId)
        {
            var adminId = GetAdminUserId();
            try
            {
                var result = await resolutionService.ApproveAsync(resolutionId, adminId, HttpContext.RequestAborted);
                return Ok(result);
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

        /// <summary>QC #222.2: xóa nghị quyết NHÁP (nhập sai không sửa được vì CreateDraft idempotent).
        /// Approved/Rejected bất biến — service chặn 409.</summary>
        [HttpDelete("resolutions/{resolutionId:guid}")]
        public async Task<IActionResult> DeleteResolution(Guid resolutionId)
        {
            var adminId = GetAdminUserId();
            try
            {
                await resolutionService.DeleteDraftAsync(resolutionId, adminId, HttpContext.RequestAborted);
                return NoContent();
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

        /// <summary>Config tỷ lệ Điều lệ hiệu lực tại asOf (defaults khi chưa cấu hình).</summary>
        [HttpGet("resolutions/config")]
        public async Task<IActionResult> GetDistributionConfig([FromQuery] Guid htxTenantId, [FromQuery] DateTime? asOf = null)
        {
            if (htxTenantId == Guid.Empty)
                return BadRequest(new { error = "htxTenantId is required." });
            return Ok(await resolutionService.GetConfigAsync(htxTenantId, asOf, HttpContext.RequestAborted));
        }

        /// <summary>Lưu version config Điều lệ mới (append-only per EffectiveFrom).</summary>
        [HttpPost("resolutions/config")]
        public async Task<IActionResult> SaveDistributionConfig([FromBody] SaveDistributionConfigRequest request)
        {
            if (request.HtxTenantId == Guid.Empty)
                return BadRequest(new { error = "HtxTenantId is required." });
            var adminId = GetAdminUserId();

            try
            {
                var dto = await resolutionService.SaveConfigAsync(
                    request.HtxTenantId, request.PatronagePoolMinPct, request.FundMinPctExternal,
                    request.UsageWeight, request.LaborWeight, request.EffectiveFrom,
                    adminId, HttpContext.RequestAborted);
                return Ok(dto);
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

        // ── Transaction classification (CE-2.1 — Đ4.1 internal/external + reconcile 511/512) ──

        /// <summary>Danh sách classification latest (filter label + kỳ theo ClassifiedAt).</summary>
        [HttpGet("classification")]
        public async Task<IActionResult> ListClassifications(
            [FromQuery] Guid htxTenantId,
            [FromQuery] string? label = null,
            [FromQuery] DateTime? from = null,
            [FromQuery] DateTime? to = null,
            [FromQuery] bool includeHistory = false)
        {
            if (htxTenantId == Guid.Empty)
                return BadRequest(new { error = "htxTenantId is required." });
            return Ok(await transactionClassifier.ListAsync(
                htxTenantId, from, to, label, includeHistory, HttpContext.RequestAborted));
        }

        /// <summary>Re-run classify toàn bộ orders của HTX trong kỳ (append-only — entry mới supersede).</summary>
        [HttpPost("classification/run")]
        public async Task<IActionResult> ClassifyPeriod([FromBody] ClassifyPeriodRequest request)
        {
            if (request.HtxTenantId == Guid.Empty)
                return BadRequest(new { error = "HtxTenantId is required." });
            var adminId = GetAdminUserId();
            var count = await transactionClassifier.ClassifyPeriodAsync(
                request.HtxTenantId, request.From, request.To, adminId, HttpContext.RequestAborted);
            return Ok(new { classified = count });
        }

        /// <summary>Classify 1 order (idempotent — kết quả giống giữ latest entry).</summary>
        [HttpPost("classification/orders/{orderId:guid}")]
        public async Task<IActionResult> ClassifyOrder(Guid orderId, [FromBody] ClassifyOrderRequest request)
        {
            if (request.HtxTenantId == Guid.Empty)
                return BadRequest(new { error = "HtxTenantId is required." });
            var adminId = GetAdminUserId();
            try
            {
                return Ok(await transactionClassifier.ClassifyOrderAsync(
                    request.HtxTenantId, orderId, adminId, HttpContext.RequestAborted));
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { error = ex.Message });
            }
        }

        /// <summary>Reconcile: Σ internal/external (legal) vs Order.IsInternalToHtx vs JE 511/512.</summary>
        [HttpGet("classification/reconcile")]
        public async Task<IActionResult> ReconcileClassification(
            [FromQuery] Guid htxTenantId,
            [FromQuery] DateTime? from = null,
            [FromQuery] DateTime? to = null)
        {
            if (htxTenantId == Guid.Empty)
                return BadRequest(new { error = "htxTenantId is required." });
            return Ok(await transactionClassifier.ReconcileAsync(
                htxTenantId, from, to, HttpContext.RequestAborted));
        }

        // ── Patronage report (CE-2.2 — Đ86.3a, computed only) ───────────────

        /// <summary>Báo cáo patronage share per member (computed live, minh họa/chưa quyết toán).</summary>
        [HttpGet("patronage")]
        public async Task<IActionResult> GetPatronage(
            [FromQuery] Guid htxTenantId,
            [FromQuery] DateTime? from = null,
            [FromQuery] DateTime? to = null)
        {
            if (htxTenantId == Guid.Empty)
                return BadRequest(new { error = "htxTenantId is required." });
            var f = from ?? new DateTime(DateTime.UtcNow.Year, 1, 1);
            var t = to ?? DateTime.UtcNow;
            return Ok(await patronageService.ComputeAsync(htxTenantId, f, t, HttpContext.RequestAborted));
        }

        // ── Quỹ chung HTX (CE-2.2 — Đ84/Đ87/Đ101, append-only) ──────────────

        /// <summary>Báo cáo quỹ: số dư + tổng theo nguồn + entries; period null = từ đầu.</summary>
        [HttpGet("fund")]
        public async Task<IActionResult> GetFundReport(
            [FromQuery] Guid htxTenantId, [FromQuery] string? period = null)
        {
            if (htxTenantId == Guid.Empty)
                return BadRequest(new { error = "htxTenantId is required." });
            return Ok(await fundService.GetReportAsync(htxTenantId, period, HttpContext.RequestAborted));
        }

        /// <summary>Ghi 1 entry quỹ (trích theo nguồn / chi Usage). Idempotent.</summary>
        [HttpPost("fund/entries")]
        public async Task<IActionResult> RecordFundEntry([FromBody] RecordFundEntryRequest request)
        {
            if (request.HtxTenantId == Guid.Empty)
                return BadRequest(new { error = "HtxTenantId is required." });
            if (!Enum.TryParse<FundEntrySource>(request.Source, ignoreCase: true, out var source))
                return BadRequest(new { error = $"Invalid Source: {request.Source}." });
            try
            {
                var entry = await fundService.RecordEntryAsync(request.HtxTenantId, request.Period,
                    source, request.Amount, request.Basis, request.DocumentRef,
                    GetAdminUserId(), HttpContext.RequestAborted);
                return Ok(entry);
            }
            catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
            catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
        }

        /// <summary>Ghi phương án định đoạt quỹ khi giải thể (Đ101).</summary>
        [HttpPost("fund/dissolution")]
        public async Task<IActionResult> SetFundDissolution([FromBody] SetFundDissolutionRequest request)
        {
            if (request.HtxTenantId == Guid.Empty)
                return BadRequest(new { error = "HtxTenantId is required." });
            try
            {
                await fundService.SetDissolutionDispositionAsync(request.HtxTenantId,
                    request.Disposition, GetAdminUserId(), HttpContext.RequestAborted);
                return Ok(new { done = true });
            }
            catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        }

        /// <summary>UC-GOV-03: toggle công khai BCTC cho thành viên (đọc bởi member statement CE-2.3).</summary>
        [HttpPost("fund/publish")]
        public async Task<IActionResult> SetPublishFinancials([FromBody] SetPublishFinancialsRequest request)
        {
            if (request.HtxTenantId == Guid.Empty)
                return BadRequest(new { error = "HtxTenantId is required." });
            try
            {
                await fundService.SetPublishFinancialsAsync(request.HtxTenantId, request.Publish,
                    HttpContext.RequestAborted);
                return Ok(new { done = true });
            }
            catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
        }

        // ── Sổ doanh thu / chi phí HTX (CE-3.1 — UC-ECO-02/03, append-only) ──

        /// <summary>Báo cáo sổ thu chi kỳ: entries + tổng theo nguồn/loại + Net.</summary>
        [HttpGet("revenue-cost")]
        public async Task<IActionResult> GetRevenueCostReport(
            [FromQuery] Guid htxTenantId, [FromQuery] string period)
        {
            if (htxTenantId == Guid.Empty || string.IsNullOrWhiteSpace(period))
                return BadRequest(new { error = "htxTenantId + period are required." });
            return Ok(await revenueCostService.GetReportAsync(htxTenantId, period, HttpContext.RequestAborted));
        }

        /// <summary>Ghi doanh thu HTX giữ lại (UC-ECO-02). Idempotent theo SourceRef.</summary>
        [HttpPost("revenue-entries")]
        public async Task<IActionResult> RecordRevenueEntry([FromBody] RecordRevenueEntryRequest request)
        {
            if (request.HtxTenantId == Guid.Empty)
                return BadRequest(new { error = "HtxTenantId is required." });
            if (!Enum.TryParse<CoopRevenueSource>(request.Source, ignoreCase: true, out var source))
                return BadRequest(new { error = $"Invalid Source: {request.Source}." });
            try
            {
                var id = await revenueCostService.RecordRevenueAsync(request.HtxTenantId, request.Period,
                    source, request.Amount, request.SourceRef, request.Description,
                    GetAdminUserId(), HttpContext.RequestAborted);
                return Ok(new { id });
            }
            catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
            catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
        }

        /// <summary>Import commission ledger kỳ → revenue entries Commission (idempotent "CLE:{id}").</summary>
        [HttpPost("revenue-entries/collect")]
        public async Task<IActionResult> CollectCommissions([FromBody] CollectCommissionsRequest request)
        {
            if (request.HtxTenantId == Guid.Empty)
                return BadRequest(new { error = "HtxTenantId is required." });
            try
            {
                var count = await revenueCostService.CollectCommissionsAsync(request.HtxTenantId,
                    request.Period, request.From, request.To, GetAdminUserId(), HttpContext.RequestAborted);
                return Ok(new { imported = count });
            }
            catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
        }

        /// <summary>Ghi chi phí phân bổ HTX (UC-ECO-03). Idempotent theo SourceRef.</summary>
        [HttpPost("cost-entries")]
        public async Task<IActionResult> RecordCostEntry([FromBody] RecordCostEntryRequest request)
        {
            if (request.HtxTenantId == Guid.Empty)
                return BadRequest(new { error = "HtxTenantId is required." });
            if (!Enum.TryParse<CoopCostCategory>(request.Category, ignoreCase: true, out var category))
                return BadRequest(new { error = $"Invalid Category: {request.Category}." });
            try
            {
                var id = await revenueCostService.RecordCostAsync(request.HtxTenantId, request.Period,
                    category, request.Amount, request.SourceRef, request.Description,
                    GetAdminUserId(), HttpContext.RequestAborted);
                return Ok(new { id });
            }
            catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
            catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
        }

        // ── Distribution runs (CE-3.1 — UC-ECO-06, Proposed only) ──────────

        /// <summary>Sinh phương án phân phối từ Approved resolution (idempotent + supersede).</summary>
        [HttpPost("distributions/generate")]
        public async Task<IActionResult> GenerateDistribution([FromBody] GenerateDistributionRequest request)
        {
            if (request.HtxTenantId == Guid.Empty)
                return BadRequest(new { error = "HtxTenantId is required." });
            try
            {
                return Ok(await distributionService.GenerateProposalAsync(request.HtxTenantId,
                    request.Period, request.PeriodFrom, request.PeriodTo,
                    GetAdminUserId(), HttpContext.RequestAborted));
            }
            catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
        }

        /// <summary>Danh sách runs của HTX (mọi version kể cả Cancelled) — filter period tuỳ chọn.</summary>
        [HttpGet("distributions")]
        public async Task<IActionResult> ListDistributionRuns(
            [FromQuery] Guid htxTenantId, [FromQuery] string? period = null)
        {
            if (htxTenantId == Guid.Empty)
                return BadRequest(new { error = "htxTenantId is required." });
            return Ok(await distributionService.ListRunsAsync(htxTenantId, period, HttpContext.RequestAborted));
        }

        /// <summary>Chi tiết 1 run + per-member details.</summary>
        [HttpGet("distributions/{runId:guid}")]
        public async Task<IActionResult> GetDistributionRun(Guid runId)
        {
            var run = await distributionService.GetRunAsync(runId, HttpContext.RequestAborted);
            return run is null ? NotFound(new { error = $"Run {runId} not found." }) : Ok(run);
        }

        /// <summary>Hủy run còn Proposed (generate lại sẽ ra version+1, run cũ giữ audit).</summary>
        [HttpPost("distributions/{runId:guid}/cancel")]
        public async Task<IActionResult> CancelDistributionRun(Guid runId)
        {
            try
            {
                await distributionService.CancelRunAsync(runId, HttpContext.RequestAborted);
                return Ok(new { done = true });
            }
            catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
        }

        /// <summary>CE-3.2: checker duyệt run — maker≠checker; snapshot TNCN withholding per detail.</summary>
        [HttpPost("distributions/{runId:guid}/approve")]
        public async Task<IActionResult> ApproveDistributionRun(Guid runId)
        {
            try
            {
                return Ok(await distributionService.ApproveRunAsync(
                    runId, GetAdminUserId(), HttpContext.RequestAborted));
            }
            catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
        }

        /// <summary>CE-3.2: tạo phiếu chi PC (JournalEntry) — chỉ run Approved, idempotent.</summary>
        [HttpPost("distributions/{runId:guid}/voucher")]
        public async Task<IActionResult> CreatePayoutVoucher(Guid runId)
        {
            try
            {
                return Ok(await distributionService.CreatePayoutVoucherAsync(
                    runId, GetAdminUserId(), HttpContext.RequestAborted));
            }
            catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
        }

        /// <summary>CE-3.2: đánh dấu đã chi ngoài hệ thống — chỉ Approved + voucher đã tạo.</summary>
        [HttpPost("distributions/{runId:guid}/mark-paid")]
        public async Task<IActionResult> MarkDistributionPaid(Guid runId)
        {
            try
            {
                return Ok(await distributionService.MarkPaidAsync(
                    runId, GetAdminUserId(), HttpContext.RequestAborted));
            }
            catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
        }


        // ── B4: document templates + generated docs ────────────────────────

        /// <summary>Mẫu platform (kèm annex theo sector) + clone riêng của HTX. Seed idempotent khi chưa có.
        /// DOCLIB-D1 (G5): alias generic /api/admin/document-templates — tenantId ↔ htxTenantId tương đương.</summary>
        [HttpGet("document-templates")]
        [HttpGet("~/api/admin/document-templates")]
        public async Task<IActionResult> ListDocumentTemplates(
            [FromQuery] Guid htxTenantId, [FromQuery] Guid? tenantId = null,
            [FromQuery] int? sector = null, [FromQuery] int? legalForm = null)
        {
            var effectiveTenantId = htxTenantId != Guid.Empty ? htxTenantId : (tenantId ?? Guid.Empty);
            if (effectiveTenantId == Guid.Empty)
                return BadRequest(new { error = "htxTenantId is required." });
            await VanAn.CoreHub.Services.Documents.DocumentTemplateSeed.EnsureSeededAsync(
                HttpContext.RequestServices.GetRequiredService<VanAn.CoreHub.Infrastructure.IVanAnDbContext>(),
                HttpContext.RequestAborted);
            var platform = await documentService.ListPlatformAsync(
                sector is int s ? (VanAn.Shared.Domain.Aggregates.DocumentAggregate.HtxSector)s : null,
                legalForm is int lf ? (VanAn.Shared.Domain.Aggregates.DocumentAggregate.LegalFormScope)lf : null,
                HttpContext.RequestAborted);
            var clones = await documentService.ListTenantClonesAsync(effectiveTenantId, HttpContext.RequestAborted);
            return Ok(new { platform, clones });
        }

        /// <summary>DOCLIB-D1: param-context cho auto-fill form — dict source-key → value từ dữ liệu hệ thống.
        /// (G5): alias generic /api/admin/document-templates/param-context + tham số tenantId tương đương.</summary>
        [HttpGet("document-templates/param-context")]
        [HttpGet("~/api/admin/document-templates/param-context")]
        public async Task<IActionResult> GetParamContext(
            [FromQuery] Guid htxTenantId, [FromQuery] Guid? tenantId,
            [FromServices] VanAn.CoreHub.Services.Documents.DocumentParamContextService paramContext)
        {
            var effectiveTenantId = htxTenantId != Guid.Empty ? htxTenantId : (tenantId ?? Guid.Empty);
            if (effectiveTenantId == Guid.Empty)
                return BadRequest(new { error = "htxTenantId is required." });
            return Ok(await paramContext.BuildAsync(effectiveTenantId, HttpContext.RequestAborted));
        }

        /// <summary>Clone mẫu platform thành bản riêng của HTX.</summary>
        [HttpPost("document-templates/{templateId:guid}/clone")]
        public async Task<IActionResult> CloneTemplate(Guid templateId, [FromBody] CloneTemplateRequest request)
        {
            try
            {
                var clone = await documentService.CloneAsync(
                    request.HtxTenantId, templateId, request.NewName ?? string.Empty, HttpContext.RequestAborted);
                return Ok(clone);
            }
            catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
        }

        /// <summary>Render mẫu → GeneratedDocument (snapshot append-only). annexSector merge phụ lục ngành.</summary>
        [HttpPost("document-templates/{templateId:guid}/render")]
        public async Task<IActionResult> RenderDocument(Guid templateId, [FromBody] RenderDocumentRequest request)
        {
            try
            {
                var doc = await documentService.RenderAsync(
                    request.HtxTenantId, templateId, request.Params ?? new Dictionary<string, string>(),
                    request.SourceRef, GetAdminUserId(),
                    request.AnnexSector is int s ? (VanAn.Shared.Domain.Aggregates.DocumentAggregate.HtxSector)s : null,
                    HttpContext.RequestAborted);
                return Ok(doc);
            }
            catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
        }

        /// <summary>Văn bản đã sinh của HTX (mới nhất trước).</summary>
        [HttpGet("documents")]
        public async Task<IActionResult> ListGeneratedDocuments([FromQuery] Guid htxTenantId)
        {
            if (htxTenantId == Guid.Empty)
                return BadRequest(new { error = "htxTenantId is required." });
            return Ok(await documentService.ListGeneratedAsync(htxTenantId, HttpContext.RequestAborted));
        }

        /// <summary>1 văn bản đã sinh — markdown snapshot (docx render client-side).</summary>
        [HttpGet("documents/{docId:guid}")]
        public async Task<IActionResult> GetGeneratedDocument([FromQuery] Guid htxTenantId, Guid docId)
        {
            if (htxTenantId == Guid.Empty)
                return BadRequest(new { error = "htxTenantId is required." });
            var doc = await documentService.GetGeneratedAsync(htxTenantId, docId, HttpContext.RequestAborted);
            return doc == null ? NotFound(new { error = "document not found" }) : Ok(doc);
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

    public sealed record RecordFundEntryRequest(
        Guid HtxTenantId,
        string Period,
        string Source,
        decimal Amount,
        string? Basis,
        string? DocumentRef);

    public sealed record SetFundDissolutionRequest(
        Guid HtxTenantId,
        string Disposition);

    public sealed record SetPublishFinancialsRequest(
        Guid HtxTenantId,
        bool Publish);

    public sealed record RecordRevenueEntryRequest(
        Guid HtxTenantId,
        string Period,
        string Source,
        decimal Amount,
        string? SourceRef,
        string? Description);

    public sealed record CollectCommissionsRequest(
        Guid HtxTenantId,
        string Period,
        DateTime From,
        DateTime To);

    public sealed record RecordCostEntryRequest(
        Guid HtxTenantId,
        string Period,
        string Category,
        decimal Amount,
        string? SourceRef,
        string? Description);

    public sealed record GenerateDistributionRequest(
        Guid HtxTenantId,
        string Period,
        DateTime PeriodFrom,
        DateTime PeriodTo);

    public sealed record CreateResolutionDraftRequest(
        Guid HtxTenantId,
        string Period,
        decimal TotalDistributable,
        decimal FundAllocationPct,
        decimal OtherFundPct,
        decimal PatronagePoolPct,
        decimal CapitalPoolPct,
        string? ResolutionRef,
        DateTime EffectiveDate,
        decimal? QuorumPct,
        decimal? ApprovalPct,
        string? MinutesRef);

    public sealed record SaveDistributionConfigRequest(
        Guid HtxTenantId,
        decimal PatronagePoolMinPct,
        decimal FundMinPctExternal,
        decimal UsageWeight,
        decimal LaborWeight,
        DateTime EffectiveFrom);

    public sealed record ClassifyPeriodRequest(Guid HtxTenantId, DateTime? From, DateTime? To);

    public sealed record ClassifyOrderRequest(Guid HtxTenantId);

    public sealed record CloneTemplateRequest(Guid HtxTenantId, string? NewName);

    public sealed record RenderDocumentRequest(
        Guid HtxTenantId,
        Dictionary<string, string>? Params,
        string? SourceRef,
        int? AnnexSector);
}
