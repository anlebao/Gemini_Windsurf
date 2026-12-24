using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.CoreHub.Services.Membership;
namespace VanAn.Gateway.Controllers
{
    /// <summary>
    /// HTX Admission Rules Phase 2c (task card: htx_admission_rules — 2026-12-24).
    /// Owner HTX tự cấu hình điều kiện kết nạp machine-checkable (OQ#4) + rule-check preview
    /// cho panel duyệt đơn. Enforcement thật nằm trong MembershipApplicationService.ApproveAsync.
    ///
    /// Auth: HtxMembershipOfficer — tenant của officer lấy từ tenant_id claim (giống applications queue).
    /// SystemAdmin có thể override bằng ?htxTenantId= (pilot ghi hộ — STRATEGY.md).
    /// </summary>
    [ApiController]
    [Route("api/membership")]
    public class HtxAdmissionRulesController(
        IHtxAdmissionRuleService ruleService,
        ILogger<HtxAdmissionRulesController> logger) : ControllerBase
    {
        private Guid ResolveHtxTenantId(Guid? htxTenantIdOverride)
        {
            if (htxTenantIdOverride is not null && User.IsInRole("SystemAdmin"))
                return htxTenantIdOverride.Value;
            var claim = User.FindFirst("tenant_id")?.Value;
            return Guid.TryParse(claim, out var id) ? id : Guid.Empty;
        }

        /// <summary>Danh sách rulesets của HTX (mọi loại thành viên, gồm cả inactive history).</summary>
        [HttpGet("admission-rules")]
        [Authorize(Policy = "HtxMembershipOfficer")]
        public async Task<IActionResult> List([FromQuery] Guid? htxTenantId = null)
        {
            var htxId = ResolveHtxTenantId(htxTenantId);
            if (htxId == Guid.Empty) return Unauthorized(new { error = "Missing tenant_id claim." });
            var rules = await ruleService.ListAsync(htxId, HttpContext.RequestAborted);
            return Ok(rules);
        }

        /// <summary>Tạo ruleset version mới — ruleset active cũ cùng loại tự deactivate (versioned).</summary>
        [HttpPost("admission-rules")]
        [Authorize(Policy = "HtxMembershipOfficer")]
        public async Task<IActionResult> Create([FromBody] UpsertHtxAdmissionRuleSetRequest request, [FromQuery] Guid? htxTenantId = null)
        {
            var htxId = ResolveHtxTenantId(htxTenantId);
            if (htxId == Guid.Empty) return Unauthorized(new { error = "Missing tenant_id claim." });
            try
            {
                var id = await ruleService.CreateAsync(htxId, request, HttpContext.RequestAborted);
                logger.LogInformation("Admission ruleset {RuleSetId} created for HTX {HtxId}", id, htxId);
                return Ok(new { id });
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { error = ex.Message });
            }
        }

        /// <summary>Cập nhật ruleset hiện có.</summary>
        [HttpPut("admission-rules/{ruleSetId:guid}")]
        [Authorize(Policy = "HtxMembershipOfficer")]
        public async Task<IActionResult> Update(Guid ruleSetId, [FromBody] UpsertHtxAdmissionRuleSetRequest request, [FromQuery] Guid? htxTenantId = null)
        {
            var htxId = ResolveHtxTenantId(htxTenantId);
            if (htxId == Guid.Empty) return Unauthorized(new { error = "Missing tenant_id claim." });
            try
            {
                await ruleService.UpdateAsync(ruleSetId, htxId, request, HttpContext.RequestAborted);
                return NoContent();
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { error = ex.Message });
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { error = ex.Message });
            }
        }

        /// <summary>Deactivate ruleset — ngừng enforce ngay, giữ audit history.</summary>
        [HttpPost("admission-rules/{ruleSetId:guid}/deactivate")]
        [Authorize(Policy = "HtxMembershipOfficer")]
        public async Task<IActionResult> Deactivate(Guid ruleSetId, [FromQuery] Guid? htxTenantId = null)
        {
            var htxId = ResolveHtxTenantId(htxTenantId);
            if (htxId == Guid.Empty) return Unauthorized(new { error = "Missing tenant_id claim." });
            try
            {
                await ruleService.DeactivateAsync(ruleSetId, htxId, HttpContext.RequestAborted);
                return NoContent();
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { error = ex.Message });
            }
        }

        /// <summary>
        /// Rule-check preview cho panel duyệt đơn — evaluate ruleset active với hồ sơ này,
        /// KHÔNG side effect. 200 với body null nghĩa là HTX chưa cấu hình rule (backward compatible).
        /// </summary>
        [HttpGet("applications/{applicationId:guid}/rule-check")]
        [Authorize(Policy = "HtxMembershipOfficer")]
        public async Task<IActionResult> RuleCheck(Guid applicationId)
        {
            try
            {
                var result = await ruleService.EvaluateApplicationAsync(applicationId, HttpContext.RequestAborted);
                return Ok(result);
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { error = ex.Message });
            }
        }
    }
}
