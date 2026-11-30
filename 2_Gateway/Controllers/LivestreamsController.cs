using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.CoreHub.Services;
using VanAn.Shared.DTOs;

namespace VanAn.Gateway.Controllers
{
    /// <summary>
    /// LIVESTREAM (SRS_Livestream_HLS_BanHang_v1.0):
    /// - Seller endpoints (RequireTenantAccess): tạo phiên/history/end/rotate-key/pin.
    /// - Public endpoints (AllowAnonymous): playback info + "đang live" cho storefront badge.
    /// - MediaMTX hooks (AllowAnonymous + X-Live-Secret shared secret): auth/publish/unpublish —
    ///   liveness TRUTH (D4), không tin client. Secret qua config Livestream:WebhookSecret.
    /// </summary>
    [ApiController]
    [Route("api/livestreams")]
    [Authorize(Policy = "RequireTenantAccess")]
    public class LivestreamsController(
        ILivestreamService livestream,
        IConfiguration configuration,
        ILogger<LivestreamsController> logger) : ControllerBase
    {
        private readonly ILivestreamService _livestream = livestream;
        private readonly IConfiguration _configuration = configuration;
        private readonly ILogger<LivestreamsController> _logger = logger;

        // ═══ Seller endpoints (staff/owner JWT) ═══════════════════════════

        [HttpPost]
        public async Task<ActionResult<CreateLivestreamResponse>> Create([FromBody] CreateLivestreamRequest request)
        {
            var tenantId = GetTenantId();
            if (tenantId == Guid.Empty)
                return Unauthorized(new { error = "Tenant ID required in JWT claim" });
            try
            {
                var (session, plainKey) = await _livestream.CreateAsync(tenantId, request?.Title);
                // D3: plaintext key + publish URL trả đúng 1 lần — DB chỉ giữ hash
                return Ok(new CreateLivestreamResponse(
                    session.Id, session.Title,
                    _livestream.PublishUrl(session.Id, plainKey),
                    _livestream.PlaybackUrl(session.Id),
                    plainKey));
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { error = ex.Message });
            }
        }

        [HttpGet]
        public async Task<ActionResult<IReadOnlyList<LivestreamHistoryItem>>> History([FromQuery] int take = 20)
        {
            var tenantId = GetTenantId();
            if (tenantId == Guid.Empty)
                return Unauthorized(new { error = "Tenant ID required in JWT claim" });
            return Ok(await _livestream.ListHistoryAsync(tenantId, take));
        }

        [HttpPost("{id:guid}/end")]
        public async Task<ActionResult> End(Guid id)
        {
            var tenantId = GetTenantId();
            if (tenantId == Guid.Empty) return Unauthorized();
            return await _livestream.EndAsync(tenantId, id)
                ? NoContent()
                : NotFound(new { error = "Session not found" });
        }

        [HttpPost("{id:guid}/revoke-key")]
        public async Task<ActionResult<object>> RevokeKey(Guid id)
        {
            var tenantId = GetTenantId();
            if (tenantId == Guid.Empty) return Unauthorized();
            var newKey = await _livestream.RotateKeyAsync(tenantId, id);
            return newKey == null
                ? NotFound(new { error = "Session not found" })
                : Ok(new { key = newKey, publishUrl = _livestream.PublishUrl(id, newKey) });
        }

        [HttpPut("{id:guid}/pinned-items")]
        public async Task<ActionResult> UpdatePinnedItems(Guid id, [FromBody] UpdatePinnedItemsRequest request)
        {
            var tenantId = GetTenantId();
            if (tenantId == Guid.Empty) return Unauthorized();
            try
            {
                return await _livestream.UpdatePinnedItemsAsync(tenantId, id, request.Items)
                    ? NoContent()
                    : NotFound(new { error = "Session not found" });
            }
            catch (ArgumentOutOfRangeException ex)
            {
                return BadRequest(new { error = ex.Message });
            }
        }

        // ═══ Public endpoints (viewer — guest OK, D9 chỉ chat cần login) ════

        [AllowAnonymous]
        [HttpGet("{id:guid}")]
        public async Task<ActionResult<LivestreamPublicDto>> GetPublic(Guid id)
        {
            var dto = await _livestream.GetPublicAsync(id);
            return dto == null ? NotFound(new { error = "Stream not found" }) : Ok(dto);
        }

        /// <summary>Badge storefront: stream đang live của tenant (mới nhất) hoặc 204.</summary>
        [AllowAnonymous]
        [HttpGet("live")]
        public async Task<ActionResult<LivestreamPublicDto>> GetLiveForTenant([FromQuery] Guid tenantId)
        {
            var dto = await _livestream.GetLiveByTenantAsync(tenantId);
            return dto == null ? NoContent() : Ok(dto);
        }

        // ═══ MediaMTX hooks (X-Live-Secret — internal VPS↔VPS only) ════════

        /// <summary>externalAuthenticationURL: mediamtx gọi TRƯỚC mọi action —
        /// action!=publish (viewer read) → allow; publish → verify path→session +
        /// secret hash + flag ON (+ wallet W4). Fail-closed.
        /// mediamtx không gắn được custom header → secret qua ?hook_secret= query.</summary>
        [AllowAnonymous]
        [HttpPost("hooks/auth")]
        public async Task<ActionResult> AuthHook([FromBody] MediamtxAuthRequest req)
        {
            if (!ValidHookSecret()) return Unauthorized();
            if (!string.Equals(req.Action, "publish", StringComparison.OrdinalIgnoreCase))
                return Ok(); // viewer read/HLS pull — public by design
            var (allowed, _, reason) = await _livestream.VerifyPublishAsync(req.Path, req.Query);
            if (!allowed)
            {
                _logger.LogWarning("Livestream auth REJECTED path={Path} ip={Ip} reason={Reason}",
                    req.Path, req.Ip, reason);
                return Unauthorized(new { error = reason });
            }
            return Ok();
        }

        /// <summary>runOnPublish: stream bắt đầu → Live + PublishedAt (bắt đầu tính phí).</summary>
        [AllowAnonymous]
        [HttpPost("hooks/publish")]
        public async Task<ActionResult> PublishHook([FromBody] MediamtxHookRequest req)
        {
            if (!ValidHookSecret()) return Unauthorized();
            return await _livestream.OnPublishAsync(req.Path)
                ? Ok()
                : NotFound(new { error = "unknown path" });
        }

        /// <summary>runOnUnpublish: stream kết thúc → Ended + chốt live.minutes (W4).</summary>
        [AllowAnonymous]
        [HttpPost("hooks/unpublish")]
        public async Task<ActionResult> UnpublishHook([FromBody] MediamtxHookRequest req)
        {
            if (!ValidHookSecret()) return Unauthorized();
            return await _livestream.OnUnpublishAsync(req.Path)
                ? Ok()
                : NotFound(new { error = "unknown path" });
        }

        // ── internals ────────────────────────────────────────────────────

        /// <summary>Shared secret cho media hooks — constant-time compare; không set = deny.
        /// Chấp nhận X-Live-Secret header (curl hooks) hoặc ?hook_secret= query
        /// (mediamtx externalAuthenticationURL không gắn được custom header).</summary>
        private bool ValidHookSecret()
        {
            var expected = _configuration["Livestream:WebhookSecret"];
            if (string.IsNullOrEmpty(expected)) return false;
            var provided = Request.Headers["X-Live-Secret"].ToString();
            if (string.IsNullOrEmpty(provided))
                provided = Request.Query["hook_secret"].ToString();
            return provided.Length == expected.Length
                && CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(provided), Encoding.UTF8.GetBytes(expected));
        }

        private Guid GetTenantId()
        {
            // Dual-read: "tenant_id" (OIDC) trước, legacy "TenantId" sau (pattern OrdersController)
            string? tenantClaim = User.FindFirst("tenant_id")?.Value
                ?? User.FindFirst("TenantId")?.Value;
            return Guid.TryParse(tenantClaim, out Guid tenantId) ? tenantId : Guid.Empty;
        }
    }
}
