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

        /// <summary>D4: list evidence cho 1 đơn — owner tra soát khiếu nại.
        /// 503 → FeatureDisabled (ẩn section); lỗi khác → list rỗng, không throw.</summary>
        public async Task<EvidenceListResult> GetEvidenceAsync(Guid orderId, CancellationToken ct = default)
        {
            try
            {
                var req = await CreateRequestAsync(HttpMethod.Get, $"api/delivery/orders/{orderId}/evidence");
                var resp = await HttpClient.SendAsync(req, ct);
                if (resp.StatusCode == System.Net.HttpStatusCode.ServiceUnavailable)
                    return new EvidenceListResult { FeatureDisabled = true };
                if (!resp.IsSuccessStatusCode)
                    return new EvidenceListResult();
                var items = await resp.Content.ReadFromJsonAsync<List<DeliveryEvidenceItemDto>>(GatewayJsonOptions, ct);
                return new EvidenceListResult { Items = items ?? [] };
            }
            catch
            {
                return new EvidenceListResult();
            }
        }

        /// <summary>D5: yêu cầu cắt clip từ edge ring buffer — mọi lỗi → Missing/ErrorCode, không throw.</summary>
        public async Task<PackingCaptureResultDto> RequestClipAsync(
            Guid orderId, DateTime fromUtc, DateTime toUtc, string? stage = null, CancellationToken ct = default)
        {
            try
            {
                var req = await CreateRequestAsync(HttpMethod.Post,
                    $"api/delivery/orders/{orderId}/evidence/clip",
                    new { fromUtc, toUtc, stage, cameraId = (Guid?)null });
                var resp = await HttpClient.SendAsync(req, ct);
                if (!resp.IsSuccessStatusCode)
                {
                    var err = await TryReadErrorAsync(resp, ct);
                    return new PackingCaptureResultDto { Success = false, ErrorCode = err ?? $"HTTP_{(int)resp.StatusCode}" };
                }
                var dto = await resp.Content.ReadFromJsonAsync<CaptureResponseDto>(GatewayJsonOptions, ct);
                return new PackingCaptureResultDto
                {
                    Success = dto?.EvidenceId != null,
                    Missing = dto?.Missing == true,
                    ErrorCode = dto?.ErrorCode
                };
            }
            catch (Exception ex)
            {
                return new PackingCaptureResultDto { Success = false, ErrorCode = ex.GetType().Name };
            }
        }

        private static async Task<string?> TryReadErrorAsync(HttpResponseMessage resp, CancellationToken ct)
        {
            try
            {
                var err = await resp.Content.ReadFromJsonAsync<ErrorDto>(GatewayJsonOptions, ct);
                return err?.Error;
            }
            catch { return null; }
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

        private sealed class ErrorDto
        {
            public string? Error { get; set; }
        }
    }

    public class PackingCaptureResultDto
    {
        public bool Success { get; set; }
        public bool Missing { get; set; }
        public string? ErrorCode { get; set; }
    }

    /// <summary>D4: kết quả GET evidence list — FeatureDisabled=true khi flag OFF (503).</summary>
    public class EvidenceListResult
    {
        public bool FeatureDisabled { get; set; }
        public IReadOnlyList<DeliveryEvidenceItemDto> Items { get; set; } = [];
    }

    /// <summary>D4: item evidence trong list (mirror Gateway ListEvidence DTO).</summary>
    public class DeliveryEvidenceItemDto
    {
        public Guid EvidenceId { get; set; }
        public string? Stage { get; set; }
        public string? Source { get; set; }
        public string? MediaType { get; set; }
        public string? MediaKey { get; set; }
        public DateTime CapturedAt { get; set; }
        public string? Url { get; set; }
        public string? QrUrl { get; set; }
    }
}
