using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Components.Authorization;
using VanAn.CoreHub.Services;

namespace VanAn.ShopERP.Services
{
    /// <summary>
    /// Phase 6: Shared base class for ShopERP API clients that call Gateway admin endpoints.
    /// Mints a short-lived SystemAdmin JWT for the current user (same pattern as TenantOnboardingApiClient).
    /// Reduces duplication across FeaturedProductApiClient, ShopInstanceApiClient, etc.
    /// </summary>
    public abstract class GatewayAdminApiClientBase
    {
        protected readonly HttpClient HttpClient;
        private readonly IJwtTokenService _jwtTokenService;
        private readonly AuthenticationStateProvider _authStateProvider;
        private readonly ILogger _logger;

        protected GatewayAdminApiClientBase(
            IHttpClientFactory httpClientFactory,
            IConfiguration configuration,
            IJwtTokenService jwtTokenService,
            AuthenticationStateProvider authStateProvider,
            ILogger logger)
        {
            HttpClient = httpClientFactory.CreateClient("GatewayClient");
            _jwtTokenService = jwtTokenService;
            _authStateProvider = authStateProvider;
            _logger = logger;

            string baseUrl = configuration["Gateway:BaseUrl"] ?? "http://localhost:5001";
            HttpClient.BaseAddress = new Uri(baseUrl);
        }

        /// <summary>
        /// Role gắn vào JWT mint cho Gateway. Mặc định SystemAdmin (admin endpoints).
        /// Membership Infrastructure (2026-09-29): subclass override "Owner" cho HtxMembershipOfficer
        /// (HTX quyết định kết nạp — KHÔNG phải SystemAdmin — SRS §3.1, §6.5).
        /// </summary>
        protected virtual string GatewayRole => "SystemAdmin";

        /// <summary>
        /// Mint a short-lived JWT (GatewayRole) for the current authenticated user.
        /// 2026-10-03 (Option B — FI SystemAdmin tenant selector): tenantIdOverride chỉ được dùng
        /// khi user hiện tại là SystemAdmin (cross-tenant) — Owner/Staff luôn dùng tenant của chính mình
        /// (chống tenant-escalation). SystemAdmin cookie không có tenant_id claim → override cho phép
        /// thao tác trên tenant được chọn (BusinessProfile, /financial).
        /// </summary>
        protected async Task<string> MintSystemAdminTokenAsync(Guid? tenantIdOverride = null)
        {
            AuthenticationState authState = await _authStateProvider.GetAuthenticationStateAsync();
            ClaimsPrincipal user = authState.User;

            // QC #220 (2026-12-25): identity phải ỔN ĐỊNH — random fallback trước đây làm
            // mỗi request một user-id khác nhau → maker-checker (maker≠checker) vô hiệu + audit
            // không truy vết được. Resolve sub → NameIdentifier; cả hai không parse được GUID
            // thì FAIL LOUD thay vì im lặng mint token với identity ngẫu nhiên.
            string? subValue = user.FindFirst("sub")?.Value;
            string? nameIdValue = user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            string? userId = subValue;
            if (!Guid.TryParse(userId, out Guid stableId))
            {
                userId = nameIdValue;
                if (!Guid.TryParse(userId, out stableId))
                {
                    throw new InvalidOperationException(
                        $"Cannot mint Gateway admin token: user '{user.Identity?.Name}' has no stable GUID identity " +
                        $"(sub='{subValue}', NameIdentifier='{nameIdValue}'). " +
                        "Kiểm tra claims khi sign-in — sub phải là user GUID.");
                }
            }

            string email = user.FindFirst("email")?.Value
                ?? user.FindFirst(ClaimTypes.Email)?.Value
                ?? "systemadmin@vanan.vn";

            // VA-FI-MVP2 Bug fix: extract REAL tenant_id from current user's claims (not Guid.Empty).
            // Guid.Empty → JWT has tenant_id=00000000-0000-0000-0000-000000000000 → Gateway controller
            // returns 401 "Missing tenant_id claim" → all Financial Intelligence UI calls fail silently.
            // Dual-read: "tenant_id" (snake_case OIDC) + legacy "TenantId" (PascalCase).
            string? tenantIdStr = user.FindFirst("tenant_id")?.Value
                ?? user.FindFirst("TenantId")?.Value;
            Guid tenantId = Guid.TryParse(tenantIdStr, out Guid tid) ? tid : Guid.Empty;

            // SystemAdmin-only override: chọn tenant cụ thể để xem/sửa dữ liệu (Option B).
            if (tenantIdOverride.HasValue && user.IsInRole("SystemAdmin"))
            {
                tenantId = tenantIdOverride.Value;
            }

            _logger.LogDebug("Minting SystemAdmin JWT for user {UserId} ({Email}), tenant {TenantId}", userId, email, tenantId);

            return _jwtTokenService.GenerateToken(
                stableId,
                email,
                GatewayRole,
                tenantId);
        }

        /// <summary>Create an HttpRequestMessage with SystemAdmin Bearer auth.</summary>
        protected async Task<HttpRequestMessage> CreateRequestAsync(HttpMethod method, string relativeUri, object? body = null, Guid? tenantIdOverride = null)
        {
            string token = await MintSystemAdminTokenAsync(tenantIdOverride);
            var request = new HttpRequestMessage(method, relativeUri);
            request.Headers.Authorization = new AuthenticationHeaderValue(JwtBearerDefaults.AuthenticationScheme, token);
            if (body != null)
            {
                request.Content = JsonContent.Create(body, options: new System.Text.Json.JsonSerializerOptions
                {
                    PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
                    Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase) }
                });
            }
            return request;
        }

        // Fix #101: Gateway serializes enums as strings (camelCase) via System.Text.Json defaults.
        // ShopERP's HttpClient must use matching options (JsonStringEnumConverter + CamelCase)
        // to deserialize DTOs containing enums (e.g., TenantDto.BusinessType).
        protected static readonly JsonSerializerOptions GatewayJsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
        };

        protected static async Task<T?> SendAndReadAsync<T>(HttpClient client, HttpRequestMessage request, CancellationToken ct = default)
        {
            HttpResponseMessage response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                // Issue #180: surface the server's error message instead of the generic
                // "Response status code does not indicate success: 400 (Bad Request)".
                string body = await response.Content.ReadAsStringAsync(ct);
                throw new InvalidOperationException(FormatApiError(body, (int)response.StatusCode));
            }
            return await response.Content.ReadFromJsonAsync<T>(GatewayJsonOptions, ct);
        }

        /// <summary>
        /// QC #217 (2026-12-25): error body của Gateway thường là JSON {"error":"..."} hoặc
        /// ProblemDetails {"title"/"detail"} — hiển thị nguyên văn cho end user là lộ raw escaped
        /// JSON + noise kỹ thuật. Extract message nghiệp vụ (vốn đã là tiếng Việt rõ ràng phía server);
        /// không parse được thì fallback trung lập, KHÔNG echo raw body/HTML vào UI.
        /// Technical detail (URL/method/status/body) vẫn có trong server logs phía gateway.
        /// </summary>
        protected static string FormatApiError(string? body, int statusCode)
        {
            if (!string.IsNullOrWhiteSpace(body))
            {
                try
                {
                    using var doc = JsonDocument.Parse(body);
                    var root = doc.RootElement;
                    foreach (var key in new[] { "error", "message", "detail", "title" })
                    {
                        if (root.TryGetProperty(key, out var prop) && prop.ValueKind == JsonValueKind.String)
                        {
                            var text = prop.GetString();
                            if (!string.IsNullOrWhiteSpace(text))
                                return $"{text} (mã {statusCode})";
                        }
                    }
                }
                catch (JsonException) { /* không phải JSON — rơi xuống fallback */ }

                // Plain-text ngắn (không phải HTML trang lỗi) thì dùng trực tiếp.
                var trimmed = body.Trim();
                if (!trimmed.StartsWith('<') && trimmed.Length <= 300)
                    return $"{trimmed} (mã {statusCode})";
            }
            return statusCode switch
            {
                400 => "Yêu cầu không hợp lệ (mã 400).",
                401 => "Phiên đăng nhập hết hạn — vui lòng đăng nhập lại (mã 401).",
                403 => "Bạn không có quyền thực hiện thao tác này (mã 403).",
                404 => "Không tìm thấy dữ liệu yêu cầu (mã 404).",
                409 => "Thao tác xung đột với dữ liệu hiện có — kiểm tra lại trạng thái (mã 409).",
                _ => $"Lỗi hệ thống (mã {statusCode}) — vui lòng thử lại hoặc báo quản trị.",
            };
        }
    }
}
