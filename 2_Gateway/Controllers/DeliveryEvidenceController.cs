using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services;
using VanAn.Gateway.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;

namespace VanAn.Gateway.Controllers
{
    /// <summary>
    /// D1 slice 2: delivery evidence — 3 chặng bàn giao (Packing/ShopHandover/Delivered).
    /// Flag: Delivery:EvidenceEnabled (default OFF → 503). Evidence không block transition (D1-D6).
    ///
    /// Auth lai như CommunityController: shipper/customer dùng X-Customer-Token /
    /// X-Customer-Device-Id; staff/owner dùng JWT bearer (tenant_id claim).
    /// </summary>
    [ApiController]
    [Route("api/delivery")]
    [Authorize]
    public class DeliveryEvidenceController(
        IVanAnDbContext dbContext,
        IDeliveryEvidenceService evidenceService,
        IDeliveryEvidenceRepository evidenceRepo,
        IR2StorageService r2Storage,
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        ILogger<DeliveryEvidenceController> logger) : ControllerBase
    {
        private bool IsEnabled => configuration.GetValue<bool>("Delivery:EvidenceEnabled");
        private IActionResult Disabled() => StatusCode(503, new { error = "Delivery evidence is disabled." });
        private string EvidenceSecret =>
            configuration["Delivery:EvidenceTokenSecret"] ?? configuration["Jwt:Secret"] ?? "";
        private const int PresignedTtlMinutes = 15;
        private const int QrRedirectTtlMinutes = 15;

        /// <summary>Shipper upload ảnh — X-Customer-Token + CommunityRole Shipper + task owner.
        /// D3: video mp4/webm/mov ≤50MB khi Delivery:EvidenceVideoEnabled ON. RequestSizeLimit
        /// vì Kestrel default 30MB < video cap.</summary>
        [HttpPost("orders/{orderId:guid}/evidence")]
        [AllowAnonymous]
        [RequestSizeLimit(55L * 1024 * 1024)]
        public async Task<IActionResult> UploadEvidence(
            Guid orderId, IFormFile file, [FromForm] string stage, CancellationToken ct)
        {
            if (!IsEnabled) return Disabled();

            var (customerId, error) = await ValidateTokenAndGetCustomerIdAsync(ct);
            if (customerId == null) return error!;

            var roleCheck = await CheckShipperRoleAsync(customerId.Value, ct);
            if (!roleCheck.IsValid) return roleCheck.Error!;

            if (file is null || file.Length == 0)
                return BadRequest(new { error = "EVID_FILE_REQUIRED" });
            if (!Enum.TryParse<DeliveryEvidenceStage>(stage, true, out var parsedStage))
                return BadRequest(new { error = "EVID_STAGE_INVALID" });

            await using var stream = file.OpenReadStream();
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms, ct);

            DeliveryEvidenceUploadResult result;
            try
            {
                result = await evidenceService.UploadShipperEvidenceAsync(
                    orderId, customerId.Value, parsedStage, ms.ToArray(), file.FileName, ct);
            }
            catch (MeteringDeniedException ex) { return MeteringDenied(ex); }

            return result.Status switch
            {
                DeliveryEvidenceUploadStatus.Ok => Created(
                    $"/api/delivery/orders/{orderId}/evidence/{result.Evidence!.Id}",
                    new { evidenceId = result.Evidence.Id, mediaKey = result.Evidence.MediaKey }),
                DeliveryEvidenceUploadStatus.OrderNotFound => NotFound(new { error = "Không tìm thấy đơn giao." }),
                DeliveryEvidenceUploadStatus.NotShipper => StatusCode(403, new { error = "EVID_NOT_SHIPPER" }),
                DeliveryEvidenceUploadStatus.UploadFailed =>
                    StatusCode(503, new { error = "EVID_UPLOAD_FAILED" }),
                _ => BadRequest(new { error = $"EVID_{result.Status.ToString().ToUpperInvariant()}" })
            };
        }

        /// <summary>Staff trigger camera bàn đóng gói — JWT tenant staff. Camera lỗi → missing:true (không block).</summary>
        [HttpPost("orders/{orderId:guid}/evidence/capture")]
        [Authorize(Policy = "RequireTenantAccess")]
        public async Task<IActionResult> CaptureEvidence(
            Guid orderId, [FromBody] CaptureEvidenceRequest req, CancellationToken ct)
        {
            if (!IsEnabled) return Disabled();

            var tenantId = GetTenantId();
            if (tenantId == Guid.Empty) return Unauthorized(new { error = "Tenant ID not found in token." });

            var stage = DeliveryEvidenceStage.Packing;
            if (req.Stage is not null)
            {
                if (!Enum.TryParse<DeliveryEvidenceStage>(req.Stage, true, out stage))
                    return BadRequest(new { error = "EVID_STAGE_INVALID" });
            }

            DeliveryEvidenceCaptureResult result;
            try
            {
                result = await evidenceService.CapturePackingEvidenceAsync(
                    tenantId, orderId, req.CameraId, stage, ct);
            }
            catch (MeteringDeniedException ex) { return MeteringDenied(ex); }

            return result.Status switch
            {
                DeliveryEvidenceCaptureStatus.Ok => Created(
                    $"/api/delivery/orders/{orderId}/evidence/{result.Evidence!.Id}",
                    new { evidenceId = result.Evidence.Id, mediaKey = result.Evidence.MediaKey }),
                DeliveryEvidenceCaptureStatus.OrderNotFound => NotFound(new { error = "Không tìm thấy đơn hàng." }),
                // D1-D6: camera lỗi/không có → missing:true, KHÔNG throw, KHÔNG block.
                _ => Ok(new { evidenceId = (Guid?)null, missing = true, errorCode = result.ErrorCode })
            };
        }

        /// <summary>
        /// D2: staff yêu cầu clip video [fromUtc,toUtc] từ edge ring buffer →
        /// agent cắt + PUT thẳng R2 → evidence video/mp4. Caps: duration ≤
        /// Delivery:ClipMaxSeconds (default 90s — cost lever đã duyệt).
        /// Camera/agent lỗi → missing:true, KHÔNG block.
        /// </summary>
        [HttpPost("orders/{orderId:guid}/evidence/clip")]
        [Authorize(Policy = "RequireTenantAccess")]
        public async Task<IActionResult> RequestClip(
            Guid orderId, [FromBody] ClipEvidenceRequest req, CancellationToken ct)
        {
            if (!IsEnabled) return Disabled();

            var tenantId = GetTenantId();
            if (tenantId == Guid.Empty) return Unauthorized(new { error = "Tenant ID not found in token." });

            if (req.ToUtc <= req.FromUtc)
                return BadRequest(new { error = "EVID_CLIP_RANGE_INVALID" });

            var maxSeconds = configuration.GetValue("Delivery:ClipMaxSeconds", 90);
            if ((req.ToUtc - req.FromUtc).TotalSeconds > maxSeconds)
                return BadRequest(new { error = "EVID_CLIP_TOO_LONG" });

            var stage = DeliveryEvidenceStage.Packing;
            if (req.Stage is not null)
            {
                if (!Enum.TryParse<DeliveryEvidenceStage>(req.Stage, true, out stage))
                    return BadRequest(new { error = "EVID_STAGE_INVALID" });
            }

            DeliveryEvidenceCaptureResult result;
            try
            {
                result = await evidenceService.RequestClipAsync(
                    tenantId, orderId, req.CameraId, req.FromUtc, req.ToUtc, stage, ct);
            }
            catch (MeteringDeniedException ex) { return MeteringDenied(ex); }

            return result.Status switch
            {
                DeliveryEvidenceCaptureStatus.Ok => Created(
                    $"/api/delivery/orders/{orderId}/evidence/{result.Evidence!.Id}",
                    new { evidenceId = result.Evidence.Id, mediaKey = result.Evidence.MediaKey }),
                DeliveryEvidenceCaptureStatus.OrderNotFound => NotFound(new { error = "Không tìm thấy đơn hàng." }),
                // D1-D6: clip lỗi/no-footage → missing:true, KHÔNG throw, KHÔNG block.
                _ => Ok(new { evidenceId = (Guid?)null, missing = true, errorCode = result.ErrorCode })
            };
        }

        /// <summary>D1 slice 3: tenant staff → ¿hay camera Purpose=Packing habilitada? Gatea el botón "Chụp ảnh đóng gói".</summary>
        [HttpGet("packing-camera")]
        [Authorize(Policy = "RequireTenantAccess")]
        public async Task<IActionResult> PackingCameraStatus(CancellationToken ct)
        {
            if (!IsEnabled) return Disabled();

            var tenantId = GetTenantId();
            if (tenantId == Guid.Empty) return Unauthorized(new { error = "Tenant ID not found in token." });

            var cam = await dbContext.ParkingCameras
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(c => c.TenantId == new TenantId(tenantId)
                    && c.Purpose == CameraPurpose.Packing
                    && c.IsEnabled)
                .Select(c => new { c.Id, c.DisplayName })
                .FirstOrDefaultAsync(ct);
            return Ok(new { available = cam != null, cameraId = cam?.Id, name = cam?.DisplayName });
        }

        /// <summary>D3: feature flags cho shipper UI — nút quay video chỉ render khi
        /// videoEnabled. 503 khi evidence flag OFF (giữ semantics "section ẩn").</summary>
        [HttpGet("evidence-flags")]
        [AllowAnonymous]
        public IActionResult EvidenceFlags()
        {
            if (!IsEnabled) return Disabled();
            return Ok(new
            {
                evidenceEnabled = true,
                videoEnabled = configuration.GetValue<bool>("Delivery:EvidenceVideoEnabled")
            });
        }

        /// <summary>Owner/staff (JWT tenant) | shipper-of-task | customer-of-order → list + presigned.</summary>
        [HttpGet("orders/{orderId:guid}/evidence")]
        [AllowAnonymous]
        public async Task<IActionResult> ListEvidence(Guid orderId, CancellationToken ct)
        {
            if (!IsEnabled) return Disabled();

            var order = await dbContext.Orders
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(o => o.Id == orderId, ct);
            if (order is null) return NotFound(new { error = "Không tìm thấy đơn hàng." });

            var authorized = await IsEvidenceReaderAsync(order, ct);
            if (!authorized) return StatusCode(403, new { error = "Bạn không có quyền xem đơn hàng này." });

            var list = await evidenceRepo.ListByOrderAsync(orderId, order.TenantId.Value, ct: ct);
            var items = list.Select(e => new
            {
                evidenceId = e.Id,
                stage = e.Stage.ToString(),
                source = e.Source.ToString(),
                mediaType = e.MediaType,
                mediaKey = e.MediaKey,
                capturedAt = e.CapturedAt,
                url = r2Storage.GetPresignedDownloadUrl(e.MediaKey, PresignedTtlMinutes),
                qrUrl = $"/d/{DeliveryEvidenceTokenSigner.CreateToken(orderId, e.Id, EvidenceSecret, QrRedirectTtlMinutes)}"
            });
            return Ok(items);
        }

        /// <summary>QR public-light: /d/{hmac-token} → 302 presigned. Sai/hết hạn → 404.</summary>
        [HttpGet("/d/{token}")]
        [AllowAnonymous]
        public async Task<IActionResult> GetByQrToken(string token, CancellationToken ct)
        {
            if (!IsEnabled) return NotFound();

            var payload = DeliveryEvidenceTokenSigner.Validate(token, EvidenceSecret);
            if (payload is null) return NotFound();

            var evidence = await dbContext.DeliveryEvidences
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.Id == payload.EvidenceId && e.OrderId == payload.OrderId, ct);
            if (evidence is null) return NotFound();

            return Redirect(r2Storage.GetPresignedDownloadUrl(evidence.MediaKey, QrRedirectTtlMinutes));
        }

        /// <summary>Phí nền tảng deny (rate-card Deny + hết ví) → 402 + hướng nạp.</summary>
        private static IActionResult MeteringDenied(MeteringDeniedException ex) =>
            new ObjectResult(new
            {
                message = ex.Message,
                serviceCode = ex.ServiceCode,
                topupUrl = "/wallet/phi-nen-tang"
            }) { StatusCode = StatusCodes.Status402PaymentRequired };

        // ── Auth helpers (mirror CommunityController) ──────────

        private Guid GetTenantId()
        {
            var claim = User.FindFirst("tenant_id")?.Value ?? User.FindFirst("TenantId")?.Value;
            return Guid.TryParse(claim, out var id) ? id : Guid.Empty;
        }

        /// <summary>Reader = tenant staff (JWT) | shipper của task | customer của order (token/device).</summary>
        private async Task<bool> IsEvidenceReaderAsync(Order order, CancellationToken ct)
        {
            var tenantId = GetTenantId();
            if (tenantId != Guid.Empty)
                return order.TenantId.Value == tenantId;

            var (identity, _, error) = await ValidateCustomerOrDeviceAsync(ct);
            if (identity == null || error != null) return false;

            if (order.CustomerId == identity.Value) return true;

            Guid? callerDeviceId = Request.Headers.TryGetValue("X-Customer-Device-Id", out var deviceHeader)
                && Guid.TryParse(deviceHeader.ToString(), out var parsedDevice) && parsedDevice != Guid.Empty
                ? parsedDevice : null;
            if (Guid.TryParse(order.CustomerDeviceId, out var orderDeviceId)
                && (orderDeviceId == identity.Value
                    || (callerDeviceId.HasValue && orderDeviceId == callerDeviceId.Value)))
                return true;

            var task = await dbContext.DeliveryTasks
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(t => t.OrderId == order.Id && t.Status != DeliveryTaskStatus.Cancelled)
                .OrderByDescending(t => t.AssignedAt)
                .FirstOrDefaultAsync(ct);
            return task != null && task.ShipperId == identity.Value;
        }

        private async Task<(Guid? CustomerId, IActionResult? Error)> ValidateTokenAndGetCustomerIdAsync(CancellationToken ct)
        {
            if (!Request.Headers.TryGetValue("X-Customer-Token", out var token) || string.IsNullOrEmpty(token))
                return (null, Unauthorized(new { error = "X-Customer-Token header is required." }));

            var (status, customerId) = await CustomerTokenValidationHelper.ValidateAsync(
                httpClientFactory, token.ToString(), ct);

            return status switch
            {
                CustomerTokenValidationStatus.Valid => (customerId, null),
                CustomerTokenValidationStatus.InvalidToken =>
                    (null, Unauthorized(new { error = "Token không hợp lệ hoặc đã hết hạn." })),
                _ => (null, StatusCode(503, new { error = "Dịch vụ đang bảo trì, vui lòng thử lại sau." }))
            };
        }

        private async Task<(Guid? Identity, bool IsGuest, IActionResult? Error)> ValidateCustomerOrDeviceAsync(CancellationToken ct)
        {
            bool hasToken = Request.Headers.TryGetValue("X-Customer-Token", out var token)
                && !string.IsNullOrEmpty(token.ToString());
            if (hasToken)
            {
                var (customerId, error) = await ValidateTokenAndGetCustomerIdAsync(ct);
                return customerId == null ? (null, false, error) : (customerId, false, null);
            }
            if (Request.Headers.TryGetValue("X-Customer-Device-Id", out var deviceHeader)
                && Guid.TryParse(deviceHeader.ToString(), out var deviceId)
                && deviceId != Guid.Empty)
            {
                return (deviceId, true, null);
            }
            return (null, false, Unauthorized(new { error = "Cần X-Customer-Token hoặc X-Customer-Device-Id." }));
        }

        private async Task<(bool IsValid, IActionResult? Error)> CheckShipperRoleAsync(Guid customerId, CancellationToken ct)
        {
            var shipperRole = await dbContext.CommunityRoles
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.CustomerId == customerId
                    && r.RoleType == CommunityRoleType.Shipper
                    && r.IsActive, ct);
            return shipperRole == null
                ? (false, StatusCode(403, new { error = "Bạn không có quyền Shipper." }))
                : (true, null);
        }
    }

    public sealed record CaptureEvidenceRequest(Guid? CameraId, string? Stage = null);

    /// <summary>D2: body cho POST .../evidence/clip — range UTC bắt buộc, stage optional.</summary>
    public sealed class ClipEvidenceRequest
    {
        public Guid? CameraId { get; init; }
        public DateTime FromUtc { get; init; }
        public DateTime ToUtc { get; init; }
        public string? Stage { get; init; }
    }
}
