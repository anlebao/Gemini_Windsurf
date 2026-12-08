using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.CoreHub.Services;

namespace VanAn.Gateway.Controllers
{
    /// <summary>
    /// A1 TNCN (task_p1_tncn_withholding): admin endpoints cho khấu trừ thuế TNCN tại nguồn.
    /// Report kỳ phục vụ kê khai/quyết toán + config per-tenant (rate/threshold/toggle).
    /// Auth: SystemAdmin Bearer JWT (platform-level — tenantId truyền explicit qua query/body).
    /// </summary>
    [ApiController]
    [Authorize(Policy = "SystemAdmin", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
    [Route("api/admin/tncn-withholding")]
    public class TncnWithholdingAdminController(
        ITncnWithholdingService tncnService,
        ILogger<TncnWithholdingAdminController> logger) : ControllerBase
    {
        private readonly ITncnWithholdingService _tncnService = tncnService;
        private readonly ILogger<TncnWithholdingAdminController> _logger = logger;

        /// <summary>GET /api/admin/tncn-withholding/report?tenantId=&amp;from=&amp;to=&amp;payeeId=</summary>
        [HttpGet("report")]
        public async Task<IActionResult> Report(
            [FromQuery] Guid tenantId,
            [FromQuery] DateTime from,
            [FromQuery] DateTime to,
            [FromQuery] Guid? payeeId = null)
        {
            if (tenantId == Guid.Empty)
                return BadRequest(new { error = "tenantId bắt buộc." });
            if (to <= from)
                return BadRequest(new { error = "Khoảng kỳ không hợp lệ (to phải sau from)." });

            try
            {
                var report = await _tncnService.GetReportAsync(tenantId, from, to, payeeId);
                return Ok(report);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error generating TNCN report for tenant {TenantId}", tenantId);
                return StatusCode(500, new { error = "Lỗi server." });
            }
        }

        /// <summary>GET /api/admin/tncn-withholding/config?tenantId=</summary>
        [HttpGet("config")]
        public async Task<IActionResult> GetConfig([FromQuery] Guid tenantId)
        {
            if (tenantId == Guid.Empty)
                return BadRequest(new { error = "tenantId bắt buộc." });

            var config = await _tncnService.GetConfigAsync(tenantId);
            return Ok(config);
        }

        /// <summary>PUT /api/admin/tncn-withholding/config — upsert 3 keys per tenant.</summary>
        [HttpPut("config")]
        public async Task<IActionResult> SaveConfig([FromBody] SaveTncnConfigBody body)
        {
            if (body == null || body.TenantId == Guid.Empty)
                return BadRequest(new { error = "tenantId bắt buộc." });

            try
            {
                await _tncnService.SaveConfigAsync(body.TenantId,
                    new TncnWithholdingConfig(body.Enabled, body.Rate, body.Threshold));
                return Ok(new { tenantId = body.TenantId, saved = true });
            }
            catch (ArgumentOutOfRangeException ex)
            {
                return BadRequest(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error saving TNCN config for tenant {TenantId}", body.TenantId);
                return StatusCode(500, new { error = "Lỗi server." });
            }
        }
    }

    public class SaveTncnConfigBody
    {
        public Guid TenantId { get; set; }
        public bool Enabled { get; set; }
        public decimal Rate { get; set; } = 0.10m;
        public decimal Threshold { get; set; } = 2_000_000m;
    }
}
