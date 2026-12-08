using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.CoreHub.Services.Compliance;
using VanAn.Shared.Domain.Aggregates.ComplianceAggregate;

namespace VanAn.Gateway.Controllers
{
    /// <summary>
    /// A2 (task_p1_invoice_obligation): compliance surface — checklist chứng từ bắt buộc
    /// theo kỳ cho từng tenant + evaluate ad-hoc (flow → chứng từ). v1 = warn-not-block.
    /// Auth: SystemAdmin Bearer JWT (tenantId truyền explicit — admin xem cross-tenant).
    /// </summary>
    [ApiController]
    [Authorize(Policy = "SystemAdmin", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
    [Route("api/admin/compliance")]
    public class ComplianceAdminController(
        IInvoiceObligationService obligationService,
        ILogger<ComplianceAdminController> logger) : ControllerBase
    {
        /// <summary>
        /// GET /api/admin/compliance/invoice-obligations?tenantId=&from=&to=
        /// → checklist chứng từ thiếu/đủ theo kỳ (orders, withdrawals, distributions).
        /// </summary>
        [HttpGet("invoice-obligations")]
        public async Task<IActionResult> Checklist(
            [FromQuery] Guid tenantId,
            [FromQuery] DateTime from,
            [FromQuery] DateTime to)
        {
            if (tenantId == Guid.Empty)
                return BadRequest(new { error = "tenantId bắt buộc." });
            if (to <= from)
                return BadRequest(new { error = "Khoảng kỳ không hợp lệ (to phải sau from)." });

            try
            {
                var items = await obligationService.GetChecklistAsync(tenantId, from, to);
                return Ok(new
                {
                    tenantId,
                    from,
                    to,
                    summary = new
                    {
                        total = items.Count,
                        missing = items.Count(i => i.Status == ObligationStatus.Missing),
                        present = items.Count(i => i.Status == ObligationStatus.Present),
                        unknown = items.Count(i => i.Status == ObligationStatus.Unknown),
                        notRequired = items.Count(i => i.Status == ObligationStatus.NotRequired)
                    },
                    items
                });
            }
            catch (InvalidOperationException ex)
            {
                return NotFound(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error building invoice-obligation checklist for tenant {TenantId}", tenantId);
                return StatusCode(500, new { error = "Lỗi server." });
            }
        }

        /// <summary>
        /// GET /api/admin/compliance/invoice-obligations/evaluate?flow=&tenantId=&buyer=&at=
        /// → evaluate ad-hoc 1 cặp (flow, seller=tenant, buyer) → chứng từ bắt buộc.
        /// </summary>
        [HttpGet("invoice-obligations/evaluate")]
        public async Task<IActionResult> Evaluate(
            [FromQuery] ObligationFlow flow,
            [FromQuery] Guid tenantId,
            [FromQuery] PartyKind buyer = PartyKind.Individual,
            [FromQuery] DateTime? at = null)
        {
            if (tenantId == Guid.Empty)
                return BadRequest(new { error = "tenantId bắt buộc." });
            try
            {
                var eval = await obligationService.EvaluateAsync(
                    flow, tenantId, buyer, at ?? DateTime.UtcNow);
                return Ok(eval);
            }
            catch (InvalidOperationException ex)
            {
                return NotFound(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error evaluating obligation for tenant {TenantId}", tenantId);
                return StatusCode(500, new { error = "Lỗi server." });
            }
        }
    }
}
