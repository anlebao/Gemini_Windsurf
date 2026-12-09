using System.Net.Http.Json;
using Microsoft.AspNetCore.Components.Authorization;
using VanAn.CoreHub.Services;

namespace VanAn.ShopERP.Services
{
    /// <summary>
    /// Sprint 7: ShopERP client for Gateway Commerce Mode admin APIs.
    /// Calls /api/admin/commerce-mode/* with SystemAdmin Bearer JWT.
    /// </summary>
    public sealed class CommerceModeApiClient : GatewayAdminApiClientBase
    {
        public CommerceModeApiClient(
            IHttpClientFactory httpClientFactory,
            IConfiguration configuration,
            IJwtTokenService jwtTokenService,
            AuthenticationStateProvider authStateProvider,
            ILogger<CommerceModeApiClient> logger)
            : base(httpClientFactory, configuration, jwtTokenService, authStateProvider, logger) { }

        public async Task<CommerceModeSettingsDto> GetSettingsAsync(CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Get, "api/admin/commerce-mode");
            return await SendAndReadAsync<CommerceModeSettingsDto>(HttpClient, req, ct) ?? new();
        }

        public async Task SetGlobalModeAsync(string mode, decimal platformFeeRate, decimal communityFundRate, decimal deliveryFee, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Post, "api/admin/commerce-mode/global", new
            {
                Mode = mode,
                PlatformFeeRate = platformFeeRate,
                CommunityFundRate = communityFundRate,
                DeliveryFee = deliveryFee
            });
            var resp = await HttpClient.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();
        }

        public async Task SetTenantOverrideAsync(Guid tenantId, string overrideMode, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Post, $"api/admin/commerce-mode/tenant/{tenantId}", new { OverrideMode = overrideMode });
            var resp = await HttpClient.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();
        }

        public async Task<string> ResolveModeAsync(Guid tenantId, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Get, $"api/admin/commerce-mode/resolve/{tenantId}");
            var result = await SendAndReadAsync<ResolveModeResult>(HttpClient, req, ct);
            return result?.ResolvedMode ?? "Marketplace";
        }

        /// <summary>
        /// Sprint 7 Q5: Confirm external payment (non-COD Reseller — VietQR/card).
        /// Creates 5-split: ExternalPayment + Settlement + DeliveryFee + Commission + PlatformFee + CommunityFund.
        /// </summary>
        public async Task<ConfirmExternalPaymentResult> ConfirmExternalPaymentAsync(
            Guid orderId, decimal amount, string paymentRef, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Post, "api/admin/commerce-mode/confirm-external-payment",
                new { OrderId = orderId, Amount = amount, PaymentRef = paymentRef });
            var resp = await HttpClient.SendAsync(req, ct);

            if (!resp.IsSuccessStatusCode)
            {
                var errorBody = await resp.Content.ReadAsStringAsync(ct);
                throw new HttpRequestException($"Confirm external payment failed ({resp.StatusCode}): {errorBody}");
            }

            return await resp.Content.ReadFromJsonAsync<ConfirmExternalPaymentResult>(GatewayJsonOptions, ct)
                   ?? new ConfirmExternalPaymentResult();
        }

        // ── A3-C: payment gateway admin (Tingee sub-merchant config + link) ──

        /// <summary>GET /api/admin/payments/config/{tenantId} — config provider của tenant.</summary>
        public async Task<List<PaymentProviderConfigItem>> GetPaymentConfigsAsync(Guid tenantId, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Get, $"api/admin/payments/config/{tenantId}");
            return await SendAndReadAsync<List<PaymentProviderConfigItem>>(HttpClient, req, ct) ?? new();
        }

        /// <summary>PUT /api/admin/payments/config — onboard/update merchant config.</summary>
        public async Task<PaymentProviderConfigItem> UpsertPaymentConfigAsync(
            Guid tenantId, string provider, string? merchantId, string? shopId,
            string? vaAccountNumber, string? vaBankBin, bool isActive, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Put, "api/admin/payments/config", new
            {
                TenantId = tenantId, Provider = provider, MerchantId = merchantId, ShopId = shopId,
                VaAccountNumber = vaAccountNumber, VaBankBin = vaBankBin, IsActive = isActive
            });
            var resp = await HttpClient.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                var errorBody = await resp.Content.ReadAsStringAsync(ct);
                throw new HttpRequestException($"Upsert payment config failed ({resp.StatusCode}): {errorBody}");
            }
            return await resp.Content.ReadFromJsonAsync<PaymentProviderConfigItem>(GatewayJsonOptions, ct)
                   ?? new PaymentProviderConfigItem();
        }

        /// <summary>POST /api/admin/payments/link — tạo/lấy payment link + QR cho đơn Reseller.</summary>
        public async Task<PaymentLinkResult> CreatePaymentLinkAsync(
            Guid tenantId, Guid orderId, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Post, "api/admin/payments/link",
                new { TenantId = tenantId, OrderId = orderId });
            var resp = await HttpClient.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                var errorBody = await resp.Content.ReadAsStringAsync(ct);
                throw new HttpRequestException($"Create payment link failed ({resp.StatusCode}): {errorBody}");
            }
            return await resp.Content.ReadFromJsonAsync<PaymentLinkResult>(GatewayJsonOptions, ct)
                   ?? new PaymentLinkResult();
        }

        /// <summary>GET /api/admin/payments/link/{orderId} — payment mới nhất của đơn; null nếu chưa có.</summary>
        public async Task<PaymentLinkResult?> GetPaymentLinkAsync(Guid orderId, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Get, $"api/admin/payments/link/{orderId}");
            var resp = await HttpClient.SendAsync(req, ct);
            if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
            resp.EnsureSuccessStatusCode();
            return await resp.Content.ReadFromJsonAsync<PaymentLinkResult>(GatewayJsonOptions, ct);
        }
    }

    // DTOs matching Gateway response shapes
    public class CommerceModeSettingsDto
    {
        public string GlobalMode { get; set; } = "Marketplace";
        public decimal DefaultPlatformFeeRate { get; set; }
        public decimal DefaultCommunityFundRate { get; set; }
        public decimal DefaultDeliveryFee { get; set; }
        public List<TenantOverrideItem> TenantOverrides { get; set; } = new();
    }

    public class TenantOverrideItem
    {
        public Guid TenantId { get; set; }
        public string TenantName { get; set; } = string.Empty;
        public string Override { get; set; } = "Inherit";
        public string ResolvedMode { get; set; } = "Marketplace";
    }

    public class ResolveModeResult
    {
        public Guid TenantId { get; set; }
        public string ResolvedMode { get; set; } = "Marketplace";
    }

    public class ConfirmExternalPaymentResult
    {
        public Guid TransactionId { get; set; }
        public decimal BalanceAfter { get; set; }
    }

    public class PaymentProviderConfigItem
    {
        public string Provider { get; set; } = string.Empty;
        public string? MerchantId { get; set; }
        public string? ShopId { get; set; }
        public string? VaAccountNumber { get; set; }
        public string? VaBankBin { get; set; }
        public bool IsActive { get; set; }
        public DateTime? UpdatedAt { get; set; }
    }

    public class PaymentLinkResult
    {
        public Guid OrderId { get; set; }
        public string Provider { get; set; } = string.Empty;
        public string ProviderOrderRef { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public string? CheckoutUrl { get; set; }
        public string? QrCodeContent { get; set; }
        public string Status { get; set; } = string.Empty;
        public DateTime? PaidAt { get; set; }
        public string? ProviderReference { get; set; }
    }
}
