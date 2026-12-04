using Microsoft.AspNetCore.Components.Authorization;
using VanAn.CoreHub.Services;

namespace VanAn.ShopERP.Services
{
    /// <summary>
    /// D1 slice 3: ShopERP client cho Gateway Delivery Evidence API.
    /// Owner-role minted JWT (RequireTenantAccess + RequireOwnerRole phía Gateway).
    /// </summary>
    public class DeliveryEvidenceApiClient : GatewayAdminApiClientBase
    {
        public DeliveryEvidenceApiClient(
            IHttpClientFactory httpClientFactory,
            IConfiguration configuration,
            IJwtTokenService jwtTokenService,
            AuthenticationStateProvider authStateProvider,
            ILogger<DeliveryEvidenceApiClient> logger)
            : base(httpClientFactory, configuration, jwtTokenService, authStateProvider, logger)
        {
        }

        protected override string GatewayRole => "Owner";

        /// <summary>Tenant có camera Purpose=Packing đang bật? Mọi lỗi → false (ẩn nút).</summary>
        public async Task<bool> HasPackingCameraAsync(CancellationToken ct = default)
        {
            try
            {
                var req = await CreateRequestAsync(HttpMethod.Get, "api/delivery/packing-camera");
                var result = await SendAndReadAsync<PackingCameraStatusDto>(HttpClient, req, ct);
                return result?.Available == true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>POST capture — camera lỗi trả missing:true (không throw).</summary>
        public async Task<PackingCaptureResultDto> CapturePackingEvidenceAsync(Guid orderId, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Post,
                $"api/delivery/orders/{orderId}/evidence/capture",
                new { cameraId = (Guid?)null, stage = "Packing" });
            var resp = await HttpClient.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
                return new PackingCaptureResultDto { Success = false, ErrorCode = $"HTTP_{(int)resp.StatusCode}" };
            var dto = await resp.Content.ReadFromJsonAsync<CaptureResponseDto>(GatewayJsonOptions, ct);
            return new PackingCaptureResultDto
            {
                Success = dto?.EvidenceId != null,
                Missing = dto?.Missing == true,
                ErrorCode = dto?.ErrorCode
            };
        }

        private sealed class PackingCameraStatusDto
        {
            public bool Available { get; set; }
        }

        private sealed class CaptureResponseDto
        {
            public Guid? EvidenceId { get; set; }
            public bool Missing { get; set; }
            public string? ErrorCode { get; set; }
        }
    }

    public class PackingCaptureResultDto
    {
        public bool Success { get; set; }
        public bool Missing { get; set; }
        public string? ErrorCode { get; set; }
    }
}
