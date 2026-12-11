using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using VanAn.CoreHub.Services.IdentityDocument;
using VanAn.Gateway.Services;
using VanAn.Shared.Domain.Aggregates.IdentityDocumentAggregate;

namespace VanAn.Gateway.Controllers
{
    /// <summary>
    /// DV-1 (2026-12-10): Customer Document Vault — giấy tờ gắn NGƯỜI (CustomerId = Vạn An
    /// Network ID), tái sử dụng cross-flow. Customer endpoints auth qua X-Customer-Token
    /// (pattern MembershipApplicationsController); review endpoints = SystemAdmin.
    ///
    /// Upload flow: client POST file → /api/v1/images/upload (folder=identity-docs) lấy
    /// R2 Key → POST đây với key + sha256 → vault entry (dedup nếu hash trùng).
    /// </summary>
    [ApiController]
    public class IdentityDocumentsController(
        IIdentityDocumentService documentService,
        IHttpClientFactory httpClientFactory,
        ILogger<IdentityDocumentsController> logger) : ControllerBase
    {
        // ── Customer (X-Customer-Token) ──────────────────────────────────────

        /// <summary>Đưa giấy tờ vào vault (key đã upload qua /api/v1/images/upload).</summary>
        [HttpPost("api/v1/identity-docs")]
        [AllowAnonymous]
        [EnableRateLimiting("image-upload")]
        public async Task<IActionResult> Attach([FromBody] AttachIdentityDocumentRequest request)
        {
            var (customerId, error) = await GetCustomerIdFromTokenAsync();
            if (error is not null) return error;

            try
            {
                var result = await documentService.AttachAsync(customerId!.Value, request, HttpContext.RequestAborted);
                return Ok(result);
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { error = ex.Message });
            }
        }

        /// <summary>"Giấy tờ của tôi" — picker cho các luồng reuse.</summary>
        [HttpGet("api/v1/identity-docs/my")]
        [AllowAnonymous]
        public async Task<IActionResult> MyDocuments()
        {
            var (customerId, error) = await GetCustomerIdFromTokenAsync();
            if (error is not null) return error;

            var docs = await documentService.ListForCustomerAsync(customerId!.Value, HttpContext.RequestAborted);
            return Ok(docs);
        }

        /// <summary>Presigned URL xem doc của chính mình (60').</summary>
        [HttpGet("api/v1/identity-docs/{id:guid}/url")]
        [AllowAnonymous]
        public async Task<IActionResult> GetUrl(Guid id)
        {
            var (customerId, error) = await GetCustomerIdFromTokenAsync();
            if (error is not null) return error;

            try
            {
                var url = await documentService.GetOwnerUrlAsync(id, customerId!.Value, ct: HttpContext.RequestAborted);
                if (url is null) return NotFound(new { error = $"Document {id} not found." });
                return Ok(new { url });
            }
            catch (UnauthorizedAccessException)
            {
                return Forbid();
            }
        }

        /// <summary>Chủ sở hữu xóa giấy tờ khỏi vault (soft delete — R2 purge qua retention worker).</summary>
        [HttpDelete("api/v1/identity-docs/{id:guid}")]
        [AllowAnonymous]
        public async Task<IActionResult> Delete(Guid id)
        {
            var (customerId, error) = await GetCustomerIdFromTokenAsync();
            if (error is not null) return error;

            try
            {
                await documentService.DeleteAsync(id, customerId!.Value, HttpContext.RequestAborted);
                return NoContent();
            }
            catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
            catch (UnauthorizedAccessException) { return Forbid(); }
        }

        /// <summary>Chủ sở hữu thay thế giấy tờ — body giống attach (key đã upload qua images/upload).</summary>
        [HttpPost("api/v1/identity-docs/{id:guid}/replace")]
        [AllowAnonymous]
        [EnableRateLimiting("image-upload")]
        public async Task<IActionResult> Replace(Guid id, [FromBody] AttachIdentityDocumentRequest request)
        {
            var (customerId, error) = await GetCustomerIdFromTokenAsync();
            if (error is not null) return error;

            try
            {
                var result = await documentService.ReplaceAsync(id, customerId!.Value, request, HttpContext.RequestAborted);
                return Ok(result);
            }
            catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
            catch (UnauthorizedAccessException) { return Forbid(); }
            catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
            catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
        }

        /// <summary>
        /// Download nội dung doc — bắt buộc cho doc .enc (NĐ13 encryption-at-rest:
        /// presigned URL chỉ trả ciphertext; server decrypt tại đây). IDOR-guarded.
        /// </summary>
        [HttpGet("api/v1/identity-docs/{id:guid}/download")]
        [AllowAnonymous]
        public async Task<IActionResult> Download(Guid id)
        {
            var (customerId, error) = await GetCustomerIdFromTokenAsync();
            if (error is not null) return error;

            try
            {
                var content = await documentService.GetOwnerContentAsync(id, customerId!.Value, HttpContext.RequestAborted);
                if (content is null) return NotFound(new { error = $"Document {id} not found." });
                return File(content.Bytes, content.ContentType, content.FileName ?? "document");
            }
            catch (UnauthorizedAccessException) { return Forbid(); }
            catch (InvalidOperationException ex)
            {
                logger.LogError(ex, "Vault download failed — encryption misconfigured");
                return StatusCode(503, new { error = "Dịch vụ giải mã tạm thời không khả dụng." });
            }
        }

        // ── SysAdmin review ─────────────────────────────────────────────────

        /// <summary>SysAdmin download nội dung doc (review .enc — server decrypt).</summary>
        [HttpGet("api/v1/admin/identity-docs/{id:guid}/download")]
        [Authorize(Policy = "SystemAdmin")]
        public async Task<IActionResult> AdminDownload(Guid id)
        {
            try
            {
                var content = await documentService.GetAdminContentAsync(id, HttpContext.RequestAborted);
                if (content is null) return NotFound(new { error = $"Document {id} not found." });
                return File(content.Bytes, content.ContentType, content.FileName ?? "document");
            }
            catch (InvalidOperationException ex)
            {
                logger.LogError(ex, "Admin vault download failed — encryption misconfigured");
                return StatusCode(503, new { error = "Dịch vụ giải mã tạm thời không khả dụng." });
            }
        }

        /// <summary>
        /// HTX officer download vault doc — chỉ doc đã attach vào hồ sơ của HTX mình.
        /// Bắt buộc cho doc .enc (presigned trả ciphertext — officer presign hỏng).
        /// </summary>
        [HttpGet("api/v1/identity-docs/{id:guid}/officer-download")]
        [Authorize(Policy = "HtxMembershipOfficer")]
        public async Task<IActionResult> OfficerDownload(Guid id)
        {
            var claim = User.FindFirst("tenant_id")?.Value ?? User.FindFirst("tenantid")?.Value;
            if (!Guid.TryParse(claim, out var tenantId) || tenantId == Guid.Empty)
                return Unauthorized(new { error = "Missing or invalid tenant_id claim." });

            try
            {
                var content = await documentService.GetOfficerContentAsync(id, tenantId, HttpContext.RequestAborted);
                if (content is null) return NotFound(new { error = $"Document {id} not found." });
                return File(content.Bytes, content.ContentType, content.FileName ?? "document");
            }
            catch (UnauthorizedAccessException) { return Forbid(); }
            catch (InvalidOperationException ex)
            {
                logger.LogError(ex, "Officer vault download failed — encryption misconfigured");
                return StatusCode(503, new { error = "Dịch vụ giải mã tạm thời không khả dụng." });
            }
        }

        /// <summary>Review queue — filter customerId/status optional.</summary>
        [HttpGet("api/v1/admin/identity-docs")]
        [Authorize(Policy = "SystemAdmin")]
        public async Task<IActionResult> ListForReview(
            [FromQuery] Guid? customerId, [FromQuery] string? status, CancellationToken ct)
        {
            IdentityDocumentStatus? statusEnum = null;
            if (!string.IsNullOrWhiteSpace(status))
            {
                if (!Enum.TryParse<IdentityDocumentStatus>(status, ignoreCase: true, out var parsed))
                    return BadRequest(new { error = $"Invalid status: {status}." });
                statusEnum = parsed;
            }

            var docs = await documentService.ListForReviewAsync(customerId, statusEnum, ct);
            return Ok(docs);
        }

        /// <summary>SysAdmin xác minh giấy tờ (Verified → tái dùng không cần review lại).</summary>
        [HttpPost("api/v1/admin/identity-docs/{id:guid}/verify")]
        [Authorize(Policy = "SystemAdmin")]
        public async Task<IActionResult> Verify(Guid id)
        {
            var adminId = GetAdminUserId();
            if (adminId == Guid.Empty) return Unauthorized(new { error = "Admin user ID not found in claims." });

            try
            {
                await documentService.VerifyAsync(id, adminId, HttpContext.RequestAborted);
                return NoContent();
            }
            catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
            catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
        }

        /// <summary>SysAdmin từ chối giấy tờ (reason bắt buộc — audit).</summary>
        [HttpPost("api/v1/admin/identity-docs/{id:guid}/reject")]
        [Authorize(Policy = "SystemAdmin")]
        public async Task<IActionResult> Reject(Guid id, [FromBody] RejectIdentityDocumentRequest request)
        {
            var adminId = GetAdminUserId();
            if (adminId == Guid.Empty) return Unauthorized(new { error = "Admin user ID not found in claims." });

            try
            {
                await documentService.RejectAsync(id, adminId, request.Reason, HttpContext.RequestAborted);
                return NoContent();
            }
            catch (KeyNotFoundException ex) { return NotFound(new { error = ex.Message }); }
            catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
            catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
        }

        // ── Helpers ──────────────────────────────────────────────────────────

        private Guid GetAdminUserId()
        {
            var claim = User.FindFirst("sub")?.Value
                ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            return Guid.TryParse(claim, out var userId) ? userId : Guid.Empty;
        }

        private async Task<(Guid? CustomerId, IActionResult? Error)> GetCustomerIdFromTokenAsync()
        {
            if (!Request.Headers.TryGetValue("X-Customer-Token", out var token) || string.IsNullOrEmpty(token))
                return (null, Unauthorized(new { error = "X-Customer-Token header is required." }));

            var (status, customerId) = await CustomerTokenValidationHelper.ValidateAsync(
                httpClientFactory, token.ToString(), HttpContext.RequestAborted);

            if (status == CustomerTokenValidationStatus.InvalidToken)
                return (null, Unauthorized(new { error = "Token không hợp lệ hoặc đã hết hạn." }));
            if (status != CustomerTokenValidationStatus.Valid || customerId is null)
                return (null, StatusCode(503, new { error = "Dịch vụ đang bảo trì, vui lòng thử lại sau." }));

            return (customerId, null);
        }
    }

    public sealed record RejectIdentityDocumentRequest(string Reason);
}
