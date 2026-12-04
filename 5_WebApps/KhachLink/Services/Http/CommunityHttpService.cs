using System.Net.Http.Headers;
using System.Net.Http.Json;
using VanAn.Shared.Domain;

namespace VanAn.KhachLink.Services.Http;

/// <summary>
/// CC-S1-T1/T2 (Sprint 1): HTTP client for Community Commerce endpoints.
/// KhachLink calls Gateway → CommunityController (Gateway-native, no YARP forward).
/// All methods require X-Customer-Token header (authenticated shipper).
/// </summary>
public class CommunityHttpService(IHttpClientFactory httpClientFactory, ILogger<CommunityHttpService> logger)
{
    private readonly HttpClient _httpClient = httpClientFactory.CreateClient("gateway");
    private readonly IHttpClientFactory _httpClientFactory = httpClientFactory;
    private readonly ILogger<CommunityHttpService> _logger = logger;

    /// <summary>
    /// GET /api/community/role — returns isShipper flag. Used by NavMenu to show/hide shipper tab.
    /// </summary>
    public async Task<bool> GetIsShipperAsync(string customerToken)
    {
        var role = await GetRoleAsync(customerToken);
        return role?.IsShipper ?? false;
    }

    /// <summary>
    /// CC-S4 (Sprint 4): GET /api/community/role — returns isShipper + isSalesman flags.
    /// </summary>
    public async Task<RoleResponse?> GetRoleAsync(string customerToken)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/api/community/role");
            request.Headers.Add("X-Customer-Token", customerToken);

            var resp = await _httpClient.SendAsync(request);
            if (!resp.IsSuccessStatusCode) return null;

            var body = await resp.Content.ReadAsStringAsync();
            return System.Text.Json.JsonSerializer.Deserialize<RoleResponse>(body,
                new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetRoleAsync failed");
            return null;
        }
    }

    /// <summary>
    /// CC-S6 (Sprint 6): GET /api/community/my-roles — all community roles (active + inactive).
    /// Used by Profile.razor to display role badges.
    /// </summary>
    public async Task<List<CommunityRoleDto>> GetMyRolesAsync(string customerToken)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/api/community/my-roles");
            request.Headers.Add("X-Customer-Token", customerToken);

            var resp = await _httpClient.SendAsync(request);
            if (!resp.IsSuccessStatusCode) return new List<CommunityRoleDto>();

            var body = await resp.Content.ReadAsStringAsync();
            return System.Text.Json.JsonSerializer.Deserialize<List<CommunityRoleDto>>(body,
                new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? new List<CommunityRoleDto>();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetMyRolesAsync failed");
            return new List<CommunityRoleDto>();
        }
    }

    /// <summary>
    /// CC-S6 (Sprint 6 v1.2): GET /api/community/my-fraud-flags — salesman self-view fraud flags.
    /// Used by Profile.razor to display fraud flag status.
    /// </summary>
    public async Task<List<MyFraudFlagDto>> GetMyFraudFlagsAsync(string customerToken)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/api/community/my-fraud-flags");
            request.Headers.Add("X-Customer-Token", customerToken);

            var resp = await _httpClient.SendAsync(request);
            if (!resp.IsSuccessStatusCode) return new List<MyFraudFlagDto>();

            var body = await resp.Content.ReadAsStringAsync();
            return System.Text.Json.JsonSerializer.Deserialize<List<MyFraudFlagDto>>(body,
                new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? new List<MyFraudFlagDto>();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetMyFraudFlagsAsync failed");
            return new List<MyFraudFlagDto>();
        }
    }

    /// <summary>
    /// CC-S4 (Sprint 4): GET /api/community/nearby-products — nearby products with commission + bonus.
    /// </summary>
    public async Task<List<NearbyProductDto>> GetNearbyProductsAsync(string customerToken, double lat, double lng, int radiusKm)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get,
                $"/api/community/nearby-products?lat={lat}&lng={lng}&radiusKm={radiusKm}");
            request.Headers.Add("X-Customer-Token", customerToken);

            var resp = await _httpClient.SendAsync(request);
            if (!resp.IsSuccessStatusCode) return new List<NearbyProductDto>();

            var body = await resp.Content.ReadAsStringAsync();
            return System.Text.Json.JsonSerializer.Deserialize<List<NearbyProductDto>>(body,
                new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetNearbyProductsAsync failed");
            return new List<NearbyProductDto>();
        }
    }

    /// <summary>
    /// Sprint 7: GET /api/community/commerce-mode — customer-facing global commerce mode.
    /// Returns "Marketplace" or "Reseller" for UI badge + price display.
    /// </summary>
    public async Task<CommerceModeResult> GetCommerceModeAsync(string customerToken)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/api/community/commerce-mode");
            request.Headers.Add("X-Customer-Token", customerToken);

            var resp = await _httpClient.SendAsync(request);
            if (!resp.IsSuccessStatusCode)
                return new CommerceModeResult { Success = false };

            var body = await resp.Content.ReadAsStringAsync();
            var data = System.Text.Json.JsonSerializer.Deserialize<CommerceModeResponse>(body,
                new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return new CommerceModeResult
            {
                Success = true,
                GlobalMode = data?.GlobalMode ?? "Marketplace",
                IsReseller = data?.IsReseller ?? false
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetCommerceModeAsync failed");
            return new CommerceModeResult { Success = false };
        }
    }

    /// <summary>
    /// CC-S4 (Sprint 4): GET /api/community/salesman/qr?productId={id} — composite QR code.
    /// </summary>
    public async Task<CompositeSalesmanQrDto?> GetSalesmanQrAsync(string customerToken, Guid productId, string? sourceDomain = null)
    {
        try
        {
            var url = $"/api/community/salesman/qr?productId={productId}";
            // sourceDomain = this KhachLink instance's host so the QR points at the right site
            // (the Gateway API host cannot be used — the customer must land on this instance).
            if (!string.IsNullOrWhiteSpace(sourceDomain))
                url += $"&sourceDomain={Uri.EscapeDataString(sourceDomain)}";
            var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Add("X-Customer-Token", customerToken);

            var resp = await _httpClient.SendAsync(request);
            if (!resp.IsSuccessStatusCode) return null;

            var body = await resp.Content.ReadAsStringAsync();
            return System.Text.Json.JsonSerializer.Deserialize<CompositeSalesmanQrDto>(body,
                new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetSalesmanQrAsync failed for product {ProductId}", productId);
            return null;
        }
    }

    /// <summary>
    /// Issue #178 ph2: GET /api/community/salesman/products — "Gian hàng của tôi":
    /// configured referral products (with composite QR + live catalog price) + products available to add.
    /// </summary>
    public async Task<SalesmanStoreDto?> GetSalesmanStoreAsync(string customerToken, string? sourceDomain = null)
    {
        try
        {
            var url = "/api/community/salesman/products";
            if (!string.IsNullOrWhiteSpace(sourceDomain))
                url += $"?sourceDomain={Uri.EscapeDataString(sourceDomain)}";
            var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Add("X-Customer-Token", customerToken);

            var resp = await _httpClient.SendAsync(request);
            if (!resp.IsSuccessStatusCode) return null;

            var body = await resp.Content.ReadAsStringAsync();
            return System.Text.Json.JsonSerializer.Deserialize<SalesmanStoreDto>(body,
                new System.Text.Json.JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase) }
                });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetSalesmanStoreAsync failed");
            return null;
        }
    }

    /// <summary>
    /// Issue #178 ph2: POST /api/community/salesman/products/add — add a product to the store
    /// (creates ProductReferralConfig with safe defaults).
    /// </summary>
    public async Task<SalesmanStoreProductDto?> AddSalesmanProductAsync(string customerToken, Guid productId)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/community/salesman/products/add");
            request.Headers.Add("X-Customer-Token", customerToken);
            request.Content = JsonContent.Create(new { ProductId = productId });

            var resp = await _httpClient.SendAsync(request);
            if (!resp.IsSuccessStatusCode) return null;

            var body = await resp.Content.ReadAsStringAsync();
            return System.Text.Json.JsonSerializer.Deserialize<SalesmanStoreProductDto>(body,
                new System.Text.Json.JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase) }
                });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "AddSalesmanProductAsync failed for product {ProductId}", productId);
            return null;
        }
    }

    /// <summary>
    /// Issue #178 ph2: POST /api/community/salesman/products/remove — remove a product from the store (soft).
    /// </summary>
    public async Task<bool> RemoveSalesmanProductAsync(string customerToken, Guid productId)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/community/salesman/products/remove");
            request.Headers.Add("X-Customer-Token", customerToken);
            request.Content = JsonContent.Create(new { ProductId = productId });

            var resp = await _httpClient.SendAsync(request);
            return resp.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "RemoveSalesmanProductAsync failed for product {ProductId}", productId);
            return false;
        }
    }

    /// <summary>
    /// CC-S4 fix: GET /api/community/referral/{code} — anonymous resolve of a scanned composite
    /// referral code into the referred product's display info (so it can be added to the cart).
    /// </summary>
    public async Task<ReferralScanDto?> ResolveReferralAsync(string referralCode)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get,
                $"/api/community/referral/{Uri.EscapeDataString(referralCode)}");

            var resp = await _httpClient.SendAsync(request);
            if (!resp.IsSuccessStatusCode) return null;

            var body = await resp.Content.ReadAsStringAsync();
            // JsonStringEnumConverter required since Gateway serializes FeaturedProductType as
            // camelCase string (JsonSerializerDefaults.Web) — Issue #177 added ProductType to the DTO.
            return System.Text.Json.JsonSerializer.Deserialize<ReferralScanDto>(body,
                new System.Text.Json.JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase) }
                });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ResolveReferralAsync failed for code {Code}", referralCode);
            return null;
        }
    }

    /// <summary>
    /// CC-S4 (Sprint 4): GET /api/community/salesman/commissions — commission summary.
    /// </summary>
    public async Task<CommissionSummaryDto?> GetCommissionsAsync(string customerToken)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/api/community/salesman/commissions");
            request.Headers.Add("X-Customer-Token", customerToken);

            var resp = await _httpClient.SendAsync(request);
            if (!resp.IsSuccessStatusCode) return null;

            var body = await resp.Content.ReadAsStringAsync();
            return System.Text.Json.JsonSerializer.Deserialize<CommissionSummaryDto>(body,
                new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetCommissionsAsync failed");
            return null;
        }
    }

    /// <summary>
    /// CC-S4 (Sprint 4): POST /api/community/app-install/attributed — attribute app install.
    /// </summary>
    public async Task<bool> AttributeInstallAsync(string customerToken, string referralCode)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/community/app-install/attributed");
            request.Headers.Add("X-Customer-Token", customerToken);
            request.Content = JsonContent.Create(new { ReferralCode = referralCode });

            var resp = await _httpClient.SendAsync(request);
            return resp.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "AttributeInstallAsync failed for code {Code}", referralCode);
            return false;
        }
    }

    /// <summary>
    /// CC-S3 (Sprint 3): Get CustomerId from customerToken via ShopERP /api/customer-identity/me.
    /// Used by ChatPanel to identify the current user (shipper or customer).
    /// </summary>
    public async Task<Guid?> GetCustomerIdAsync(string customerToken)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/api/customer-identity/me");
            request.Headers.Add("X-Customer-Token", customerToken);

            var resp = await _httpClient.SendAsync(request);
            if (!resp.IsSuccessStatusCode) return null;

            var body = await resp.Content.ReadAsStringAsync();
            var data = System.Text.Json.JsonSerializer.Deserialize<CustomerIdResponse>(body,
                new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return data?.CustomerId;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetCustomerIdAsync failed");
            return null;
        }
    }

    /// <summary>
    /// GET /api/community/nearby-orders?lat={lat}&amp;lng={lng}&amp;radiusKm={radius}
    /// Returns DELIVERY orders within radius, sorted by distance.
    /// </summary>
    public async Task<NearbyOrdersResult> GetNearbyOrdersAsync(string customerToken, double lat, double lng, int radiusKm)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get,
                $"/api/community/nearby-orders?lat={lat}&lng={lng}&radiusKm={radiusKm}");
            request.Headers.Add("X-Customer-Token", customerToken);

            var resp = await _httpClient.SendAsync(request);
            var body = await resp.Content.ReadAsStringAsync();

            if (resp.IsSuccessStatusCode)
            {
                var orders = System.Text.Json.JsonSerializer.Deserialize<List<NearbyOrderDto>>(body,
                    new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                    ?? new List<NearbyOrderDto>();
                return new NearbyOrdersResult { Success = true, Orders = orders };
            }

            var err = System.Text.Json.JsonSerializer.Deserialize<ErrorResponse>(body,
                new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return new NearbyOrdersResult
            {
                Success = false,
                ErrorCode = (int)resp.StatusCode,
                ErrorMessage = err?.Error ?? $"Lỗi {resp.StatusCode}"
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetNearbyOrdersAsync failed");
            return new NearbyOrdersResult { Success = false, ErrorMessage = "Lỗi kết nối." };
        }
    }

    /// <summary>
    /// GET /api/community/my-deliveries
    /// Returns the shipper's active delivery tasks (Assigned/PickedUp/OutForDelivery).
    /// </summary>
    public async Task<MyDeliveriesResult> GetMyActiveDeliveriesAsync(string customerToken)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/api/community/my-deliveries");
            request.Headers.Add("X-Customer-Token", customerToken);

            var resp = await _httpClient.SendAsync(request);
            var body = await resp.Content.ReadAsStringAsync();

            if (resp.IsSuccessStatusCode)
            {
                var deliveries = System.Text.Json.JsonSerializer.Deserialize<List<ActiveDeliveryDto>>(body,
                    new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                    ?? new List<ActiveDeliveryDto>();
                return new MyDeliveriesResult { Success = true, Deliveries = deliveries };
            }

            var err = System.Text.Json.JsonSerializer.Deserialize<ErrorResponse>(body,
                new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return new MyDeliveriesResult
            {
                Success = false,
                ErrorCode = (int)resp.StatusCode,
                ErrorMessage = err?.Error ?? $"Lỗi {resp.StatusCode}"
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetMyActiveDeliveriesAsync failed");
            return new MyDeliveriesResult { Success = false, ErrorMessage = "Lỗi kết nối." };
        }
    }

    /// <summary>
    /// POST /api/community/orders/{orderId}/accept
    /// Accept an order for delivery. Returns 409 if already assigned.
    /// </summary>
    public async Task<AcceptOrderResult> AcceptOrderAsync(string customerToken, Guid orderId)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, $"/api/community/orders/{orderId}/accept");
            request.Headers.Add("X-Customer-Token", customerToken);

            var resp = await _httpClient.SendAsync(request);
            var body = await resp.Content.ReadAsStringAsync();

            if (resp.IsSuccessStatusCode)
            {
                var data = System.Text.Json.JsonSerializer.Deserialize<AcceptSuccessResponse>(body,
                    new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                return new AcceptOrderResult
                {
                    Success = true,
                    DeliveryTaskId = data?.DeliveryTaskId ?? Guid.Empty,
                    Status = data?.Status ?? "Assigned"
                };
            }

            var err = System.Text.Json.JsonSerializer.Deserialize<ErrorResponse>(body,
                new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return new AcceptOrderResult
            {
                Success = false,
                ErrorCode = (int)resp.StatusCode,
                ErrorMessage = err?.Error ?? $"Lỗi {resp.StatusCode}"
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "AcceptOrderAsync failed for {OrderId}", orderId);
            return new AcceptOrderResult { Success = false, ErrorMessage = "Lỗi kết nối." };
        }
    }

    /// <summary>
    /// CC-S2 (Sprint 2): POST /api/community/orders/{orderId}/pickup
    /// Mark the active DeliveryTask as PickedUp.
    /// </summary>
    public async Task<DeliveryTransitionResult> PickupOrderAsync(string customerToken, Guid orderId)
        => await PostDeliveryTransitionAsync(customerToken, orderId, "pickup");

    /// <summary>
    /// CC-S2 (Sprint 2): POST /api/community/orders/{orderId}/delivering
    /// Mark the active DeliveryTask as OutForDelivery.
    /// </summary>
    public async Task<DeliveryTransitionResult> StartDeliveringAsync(string customerToken, Guid orderId)
        => await PostDeliveryTransitionAsync(customerToken, orderId, "delivering");

    /// <summary>
    /// CC-S2 (Sprint 2): POST /api/community/orders/{orderId}/delivered
    /// Mark the active DeliveryTask as Delivered + Order → completed.
    /// </summary>
    public async Task<DeliveryTransitionResult> CompleteDeliveryAsync(string customerToken, Guid orderId)
        => await PostDeliveryTransitionAsync(customerToken, orderId, "delivered");

    /// <summary>
    /// CC-S2 (Sprint 2): POST /api/community/orders/{orderId}/failed
    /// Mark the active DeliveryTask as Failed with reason.
    /// </summary>
    public async Task<DeliveryTransitionResult> FailDeliveryAsync(string customerToken, Guid orderId, string reason)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, $"/api/community/orders/{orderId}/failed");
            request.Headers.Add("X-Customer-Token", customerToken);
            request.Content = JsonContent.Create(new { Reason = reason });

            var resp = await _httpClient.SendAsync(request);
            var body = await resp.Content.ReadAsStringAsync();

            if (resp.IsSuccessStatusCode)
            {
                var data = System.Text.Json.JsonSerializer.Deserialize<DeliveryTransitionResponse>(body,
                    new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                return new DeliveryTransitionResult
                {
                    Success = true,
                    DeliveryTaskId = data?.DeliveryTaskId ?? Guid.Empty,
                    Status = data?.Status ?? "Unknown"
                };
            }

            var err = System.Text.Json.JsonSerializer.Deserialize<ErrorResponse>(body,
                new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return new DeliveryTransitionResult
            {
                Success = false,
                ErrorCode = (int)resp.StatusCode,
                ErrorMessage = err?.Error ?? $"Lỗi {resp.StatusCode}"
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "FailDeliveryAsync failed for {OrderId}", orderId);
            return new DeliveryTransitionResult { Success = false, ErrorMessage = "Lỗi kết nối." };
        }
    }

    /// <summary>
    /// CC-S2 (Sprint 2): POST /api/community/location/update
    /// Record a GPS location ping for the DeliveryTask.
    /// </summary>
    public async Task<bool> UpdateLocationAsync(string customerToken, string deliveryTaskId, double lat, double lng)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/community/location/update");
            request.Headers.Add("X-Customer-Token", customerToken);
            request.Content = JsonContent.Create(new LocationUpdateRequest
            {
                DeliveryTaskId = deliveryTaskId,
                Lat = lat,
                Lng = lng
            });

            var resp = await _httpClient.SendAsync(request);
            return resp.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "UpdateLocationAsync failed for task {TaskId}", deliveryTaskId);
            return false;
        }
    }

    private async Task<DeliveryTransitionResult> PostDeliveryTransitionAsync(string customerToken, Guid orderId, string action)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, $"/api/community/orders/{orderId}/{action}");
            request.Headers.Add("X-Customer-Token", customerToken);

            var resp = await _httpClient.SendAsync(request);
            var body = await resp.Content.ReadAsStringAsync();

            if (resp.IsSuccessStatusCode)
            {
                var data = System.Text.Json.JsonSerializer.Deserialize<DeliveryTransitionResponse>(body,
                    new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                return new DeliveryTransitionResult
                {
                    Success = true,
                    DeliveryTaskId = data?.DeliveryTaskId ?? Guid.Empty,
                    Status = data?.Status ?? "Unknown"
                };
            }

            var err = System.Text.Json.JsonSerializer.Deserialize<ErrorResponse>(body,
                new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return new DeliveryTransitionResult
            {
                Success = false,
                ErrorCode = (int)resp.StatusCode,
                ErrorMessage = err?.Error ?? $"Lỗi {resp.StatusCode}"
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "PostDeliveryTransitionAsync failed for {OrderId} action {Action}", orderId, action);
            return new DeliveryTransitionResult { Success = false, ErrorMessage = "Lỗi kết nối." };
        }
    }

    /// <summary>
    /// D2/D3/D6 (2026-09-17): GET /api/community/orders/{orderId}/tracking
    /// Buyer-accessible tracking snapshot (shop / delivery / latest shipper coords).
    /// Works for the order's customer, a guest (device id) and the assigned shipper —
    /// replaces the shipper-only nearby-orders call the customer page used before.
    /// </summary>
    public async Task<OrderTrackingResult> GetOrderTrackingAsync(string? customerToken, Guid? customerDeviceId, Guid orderId)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, $"/api/community/orders/{orderId}/tracking");
            AddIdentityHeader(request, customerToken, customerDeviceId);

            var resp = await _httpClient.SendAsync(request);
            var body = await resp.Content.ReadAsStringAsync();

            if (resp.IsSuccessStatusCode)
            {
                var dto = System.Text.Json.JsonSerializer.Deserialize<OrderTrackingDto>(body,
                    new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                return new OrderTrackingResult { Success = true, Tracking = dto };
            }

            var err = System.Text.Json.JsonSerializer.Deserialize<ErrorResponse>(body,
                new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return new OrderTrackingResult
            {
                Success = false,
                ErrorCode = (int)resp.StatusCode,
                ErrorMessage = err?.Error ?? $"Lỗi {resp.StatusCode}"
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetOrderTrackingAsync failed for {OrderId}", orderId);
            return new OrderTrackingResult { Success = false, ErrorMessage = "Lỗi kết nối." };
        }
    }

    /// <summary>
    /// D1 slice 3 (2026-12): GET /api/delivery/orders/{orderId}/evidence
    /// List ảnh bằng chứng bàn giao cho shipper-of-task. 503 → flag Delivery:EvidenceEnabled OFF
    /// (FeatureDisabled=true — UI ẩn nút chụp, không phải lỗi).
    /// </summary>
    public async Task<DeliveryEvidenceListResult> GetDeliveryEvidenceAsync(string customerToken, Guid orderId)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, $"/api/delivery/orders/{orderId}/evidence");
            request.Headers.Add("X-Customer-Token", customerToken);

            var resp = await _httpClient.SendAsync(request);
            var body = await resp.Content.ReadAsStringAsync();

            if (resp.StatusCode == System.Net.HttpStatusCode.ServiceUnavailable)
                return new DeliveryEvidenceListResult { Success = true, FeatureDisabled = true, Items = [] };

            if (resp.IsSuccessStatusCode)
            {
                var items = System.Text.Json.JsonSerializer.Deserialize<List<DeliveryEvidenceItemDto>>(body,
                    new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
                return new DeliveryEvidenceListResult { Success = true, Items = items };
            }

            return new DeliveryEvidenceListResult
            {
                Success = false,
                ErrorCode = (int)resp.StatusCode,
                ErrorMessage = $"Lỗi {resp.StatusCode}"
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetDeliveryEvidenceAsync failed for {OrderId}", orderId);
            return new DeliveryEvidenceListResult { Success = false, ErrorMessage = "Lỗi kết nối." };
        }
    }

    /// <summary>
    /// D3 (2026-12): GET /api/delivery/evidence-flags — videoEnabled gate nút quay.
    /// 503 → feature disabled (caller ẩn section). Lỗi mạng → VideoEnabled=false.
    /// </summary>
    public async Task<DeliveryEvidenceFlagsResult> GetDeliveryEvidenceFlagsAsync(string customerToken)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/api/delivery/evidence-flags");
            request.Headers.Add("X-Customer-Token", customerToken);
            var resp = await _httpClient.SendAsync(request);
            if (resp.StatusCode == System.Net.HttpStatusCode.ServiceUnavailable)
                return new DeliveryEvidenceFlagsResult { Success = true, FeatureDisabled = true };
            if (resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync();
                var dto = System.Text.Json.JsonSerializer.Deserialize<DeliveryEvidenceFlagsDto>(body,
                    new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                return new DeliveryEvidenceFlagsResult
                { Success = true, VideoEnabled = dto?.VideoEnabled ?? false };
            }
            return new DeliveryEvidenceFlagsResult { Success = false, ErrorCode = (int)resp.StatusCode };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetDeliveryEvidenceFlagsAsync failed");
            return new DeliveryEvidenceFlagsResult { Success = false };
        }
    }

    private sealed class DeliveryEvidenceFlagsDto
    {
        public bool VideoEnabled { get; set; }
    }

    /// <summary>
    /// D1 slice 3 (2026-12): POST /api/delivery/orders/{orderId}/evidence (multipart)
    /// Shipper upload ảnh bằng chứng theo stage (ShopHandover/Delivered).
    /// </summary>
    public async Task<DeliveryEvidenceUploadResult> UploadDeliveryEvidenceAsync(
        string customerToken, Guid orderId, string stage, Stream fileContent, string fileName, string contentType)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, $"/api/delivery/orders/{orderId}/evidence");
            request.Headers.Add("X-Customer-Token", customerToken);

            var form = new MultipartFormDataContent();
            var streamContent = new StreamContent(fileContent);
            streamContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(
                string.IsNullOrEmpty(contentType) ? "application/octet-stream" : contentType);
            form.Add(streamContent, "file", fileName);
            form.Add(new StringContent(stage), "stage");
            request.Content = form;

            var resp = await _httpClient.SendAsync(request);
            var body = await resp.Content.ReadAsStringAsync();

            if (resp.IsSuccessStatusCode)
            {
                var data = System.Text.Json.JsonSerializer.Deserialize<DeliveryEvidenceUploadResponse>(body,
                    new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                return new DeliveryEvidenceUploadResult
                {
                    Success = true,
                    EvidenceId = data?.EvidenceId ?? Guid.Empty,
                    MediaKey = data?.MediaKey ?? string.Empty
                };
            }

            var err = System.Text.Json.JsonSerializer.Deserialize<ErrorResponse>(body,
                new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return new DeliveryEvidenceUploadResult
            {
                Success = false,
                ErrorCode = (int)resp.StatusCode,
                ErrorMessage = err?.Error ?? $"Lỗi {resp.StatusCode}"
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "UploadDeliveryEvidenceAsync failed for {OrderId} stage {Stage}", orderId, stage);
            return new DeliveryEvidenceUploadResult { Success = false, ErrorMessage = "Lỗi kết nối." };
        }
    }

    /// <summary>
    /// D6 (2026-09-17): X-Customer-Token when logged in, otherwise X-Customer-Device-Id (guest).
    /// 2026-11-13: send BOTH when both exist — a logged-in customer may own guest-placed orders
    /// keyed by the device id; the server uses the device header as an access fallback.
    /// </summary>
    private static void AddIdentityHeader(HttpRequestMessage request, string? customerToken, Guid? customerDeviceId)
    {
        if (!string.IsNullOrEmpty(customerToken))
            request.Headers.Add("X-Customer-Token", customerToken);
        if (customerDeviceId.HasValue && customerDeviceId.Value != Guid.Empty)
            request.Headers.Add("X-Customer-Device-Id", customerDeviceId.Value.ToString());
    }
}

// === DTOs ===

public class NearbyOrderDto
{
    public Guid OrderId { get; set; }
    public Guid TenantId { get; set; }
    public string ShopName { get; set; } = string.Empty;
    public double ShopLat { get; set; }
    public double ShopLng { get; set; }
    public string? DeliveryAddress { get; set; }
    public double? DeliveryLat { get; set; }
    public double? DeliveryLng { get; set; }
    public decimal TotalAmount { get; set; }
    public string Status { get; set; } = string.Empty;
    public double DistanceKm { get; set; }
}

public class OrderTrackingDto
{
    public Guid OrderId { get; set; }
    public string OrderStatus { get; set; } = "pending";
    public string DeliveryStatus { get; set; } = "Pending";
    public Guid? ShipperId { get; set; }
    public string? DeliveryAddress { get; set; }
    public string? ShopName { get; set; }
    public double? ShopLat { get; set; }
    public double? ShopLng { get; set; }
    public double? DeliveryLat { get; set; }
    public double? DeliveryLng { get; set; }
    public double? ShipperLat { get; set; }
    public double? ShipperLng { get; set; }
    public DateTime? LocationUpdatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class OrderTrackingResult
{
    public bool Success { get; set; }
    public OrderTrackingDto? Tracking { get; set; }
    public int ErrorCode { get; set; }
    public string ErrorMessage { get; set; } = string.Empty;
}

public class NearbyOrdersResult
{
    public bool Success { get; set; }
    public List<NearbyOrderDto> Orders { get; set; } = new();
    public int ErrorCode { get; set; }
    public string ErrorMessage { get; set; } = string.Empty;
}

public class AcceptOrderResult
{
    public bool Success { get; set; }
    public Guid DeliveryTaskId { get; set; }
    public string Status { get; set; } = string.Empty;
    public int ErrorCode { get; set; }
    public string ErrorMessage { get; set; } = string.Empty;
}

public class MyDeliveriesResult
{
    public bool Success { get; set; }
    public List<ActiveDeliveryDto> Deliveries { get; set; } = new();
    public int ErrorCode { get; set; }
    public string ErrorMessage { get; set; } = string.Empty;
}

public class ActiveDeliveryDto
{
    public Guid OrderId { get; set; }
    public Guid DeliveryTaskId { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTime AssignedAt { get; set; }
    public DateTime? PickedUpAt { get; set; }
    public DateTime? OutForDeliveryAt { get; set; }
}

public class AcceptSuccessResponse
{
    public Guid DeliveryTaskId { get; set; }
    public Guid OrderId { get; set; }
    public string Status { get; set; } = string.Empty;
}

public class ErrorResponse
{
    public string? Error { get; set; }
}

public class CommerceModeResult
{
    public bool Success { get; set; }
    public string GlobalMode { get; set; } = "Marketplace";
    public bool IsReseller { get; set; }
}

public class CommerceModeResponse
{
    public string GlobalMode { get; set; } = "Marketplace";
    public bool IsReseller { get; set; }
}

public class RoleResponse
{
    public bool IsShipper { get; set; }
    public bool IsSalesman { get; set; }
    public bool IsShopOwner { get; set; }
}

public class CommunityRoleDto
{
    public string RoleType { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public DateTime ActivatedAt { get; set; }
    public DateTime? DeactivatedAt { get; set; }
    public string? SalesmanCode { get; set; }
}

public class MyFraudFlagDto
{
    public Guid Id { get; set; }
    public Guid? CustomerId { get; set; }
    public string EntityType { get; set; } = string.Empty;
    public Guid EntityId { get; set; }
    public int RiskScore { get; set; }
    public string RiskFactors { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}

public class CustomerIdResponse
{
    public Guid? CustomerId { get; set; }
    public string? FullName { get; set; }
    public string? PhoneNumber { get; set; }
}

public class DeliveryTransitionResult
{
    public bool Success { get; set; }
    public Guid DeliveryTaskId { get; set; }
    public string Status { get; set; } = string.Empty;
    public int ErrorCode { get; set; }
    public string ErrorMessage { get; set; } = string.Empty;
}

public class DeliveryTransitionResponse
{
    public Guid DeliveryTaskId { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? Reason { get; set; }
    public DateTime? Timestamp { get; set; }
}

public class LocationUpdateRequest
{
    public string DeliveryTaskId { get; set; } = string.Empty;
    public double Lat { get; set; }
    public double Lng { get; set; }
}

// === CC-S4 (Sprint 4) Salesman DTOs ===

public class NearbyProductDto
{
    public Guid ProductId { get; set; }
    public Guid TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public string ShopName { get; set; } = string.Empty;
    public double DistanceKm { get; set; }
    public decimal? CommissionRate { get; set; }
    public decimal? AppInstallBonus { get; set; }
    public string? ProductShortCode { get; set; }
    public bool HasReferralConfig { get; set; }
}

public class CompositeSalesmanQrDto
{
    public string SalesmanCode { get; set; } = string.Empty;
    public string ProductShortCode { get; set; } = string.Empty;
    public string CompositeCode { get; set; } = string.Empty;
    public string QrUrl { get; set; } = string.Empty;
    public Guid ProductId { get; set; }
}

// === Issue #178 ph2 — "Gian hàng của tôi" DTOs ===

public class SalesmanStoreDto
{
    public List<SalesmanStoreProductDto> Products { get; set; } = new();
    public List<SalesmanAddableProductDto> AvailableForAdd { get; set; } = new();
}

public class SalesmanStoreProductDto
{
    public Guid ProductId { get; set; }
    public Guid TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public FeaturedProductType ProductType { get; set; } = FeaturedProductType.Paid;
    public string? ImageUrl { get; set; }
    public string ShopName { get; set; } = string.Empty;
    public decimal CommissionRate { get; set; }
    public decimal AppInstallBonus { get; set; }
    public string ProductShortCode { get; set; } = string.Empty;
    public string CompositeCode { get; set; } = string.Empty;
    public string QrUrl { get; set; } = string.Empty;
}

public class SalesmanAddableProductDto
{
    public Guid ProductId { get; set; }
    public Guid TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public FeaturedProductType ProductType { get; set; } = FeaturedProductType.Paid;
    public string? ImageUrl { get; set; }
    public string ShopName { get; set; } = string.Empty;
}

/// <summary>CC-S4 fix: resolved scanned referral code → referred product display info.</summary>
public class ReferralScanDto
{
    public Guid SalesmanId { get; set; }
    public string SalesmanCode { get; set; } = string.Empty;
    public string ProductShortCode { get; set; } = string.Empty;
    public string ReferralCode { get; set; } = string.Empty;
    public Guid ProductId { get; set; }
    public Guid TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public decimal VatRate { get; set; } = 0.10m;
    public string? ImageUrl { get; set; }
    public string? Description { get; set; }
    public bool IsFree { get; set; }

    /// <summary>Issue #177: FeaturedProductType from Gateway (Paid/Free/Charity) — used to set
    /// ProductDto.ProductType so cart/checkout C2/C3 logic (free notice, charity donation step) works.</summary>
    public FeaturedProductType ProductType { get; set; } = FeaturedProductType.Paid;
}

public class CommissionSummaryDto
{
    public decimal TotalSales { get; set; }
    public decimal TotalCommission { get; set; }
    public decimal PendingCommission { get; set; }
    public decimal PaidCommission { get; set; }
    public decimal HeldCommission { get; set; }
    public decimal RejectedCommission { get; set; }
    public decimal TotalAppInstallBonus { get; set; }
    public decimal PendingAppInstallBonus { get; set; }
    public decimal PaidAppInstallBonus { get; set; }
    public List<CommissionRecordDto> CommissionRecords { get; set; } = new();
    public List<AppInstallBonusRecordDto> AppInstallBonusRecords { get; set; } = new();
}

public class CommissionRecordDto
{
    public Guid Id { get; set; }
    public Guid? OrderId { get; set; }
    public Guid ProductId { get; set; }
    public decimal OrderTotal { get; set; }
    public decimal CommissionRate { get; set; }
    public decimal CommissionAmount { get; set; }
    public string Status { get; set; } = string.Empty;
    public int RiskScore { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class AppInstallBonusRecordDto
{
    public Guid Id { get; set; }
    public Guid CustomerId { get; set; }
    public Guid ProductId { get; set; }
    public decimal BonusAmount { get; set; }
    public string Status { get; set; } = string.Empty;
    public int RiskScore { get; set; }
    public DateTime InstalledAt { get; set; }
}

// === D1 slice 3: delivery evidence DTOs ===

public class DeliveryEvidenceListResult
{
    public bool Success { get; set; }
    /// <summary>Flag Delivery:EvidenceEnabled OFF phía Gateway (503) — UI ẩn nút chụp.</summary>
    public bool FeatureDisabled { get; set; }
    public List<DeliveryEvidenceItemDto> Items { get; set; } = [];
    public int ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }
}

/// <summary>D3: GET /api/delivery/evidence-flags result.</summary>
public class DeliveryEvidenceFlagsResult
{
    public bool Success { get; set; }
    /// <summary>Evidence flag OFF phía Gateway (503) — UI ẩn toàn section.</summary>
    public bool FeatureDisabled { get; set; }
    public bool VideoEnabled { get; set; }
    public int? ErrorCode { get; set; }
}

public class DeliveryEvidenceItemDto
{
    public Guid EvidenceId { get; set; }
    public string Stage { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public string MediaType { get; set; } = string.Empty;
    public string MediaKey { get; set; } = string.Empty;
    public DateTime CapturedAt { get; set; }
    public string? Url { get; set; }
    public string? QrUrl { get; set; }
}

public class DeliveryEvidenceUploadResult
{
    public bool Success { get; set; }
    public Guid EvidenceId { get; set; }
    public string MediaKey { get; set; } = string.Empty;
    public int ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }
}

public class DeliveryEvidenceUploadResponse
{
    public Guid EvidenceId { get; set; }
    public string MediaKey { get; set; } = string.Empty;
}
