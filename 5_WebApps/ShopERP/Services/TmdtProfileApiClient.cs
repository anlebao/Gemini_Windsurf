using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Components.Authorization;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Compliance;

namespace VanAn.ShopERP.Services;

public sealed record TmdtProfileLoadResult(
    bool Success,
    LegalProfileDto? Profile = null,
    string? ErrorMessage = null);

public sealed record TmdtProfileSaveResult(
    bool Success,
    LegalProfileDto? Profile = null,
    string? ErrorMessage = null,
    IReadOnlyDictionary<string, string>? ValidationErrors = null);

public interface ITmdtProfileApiClient
{
    Task<TmdtProfileLoadResult> GetProfileAsync(CancellationToken ct = default);
    Task<TmdtProfileSaveResult> SaveProfileAsync(SaveLegalProfileRequest request, CancellationToken ct = default);
}

/// <summary>
/// BCT Compliance G2: ShopERP HTTP client cho Gateway /api/v1/tenants/me/legal-profile.
/// Giữ nguyên role thật của user trong JWT (Owner thấy CCCD đầy đủ, role khác thấy masked).
/// </summary>
public sealed class TmdtProfileApiClient : ITmdtProfileApiClient
{
    private const string Endpoint = "api/v1/tenants/me/legal-profile";

    private static readonly JsonSerializerOptions GatewayJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private readonly HttpClient _httpClient;
    private readonly IJwtTokenService _jwtTokenService;
    private readonly AuthenticationStateProvider _authStateProvider;
    private readonly ILogger<TmdtProfileApiClient> _logger;

    public TmdtProfileApiClient(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        IJwtTokenService jwtTokenService,
        AuthenticationStateProvider authStateProvider,
        ILogger<TmdtProfileApiClient> logger)
    {
        _httpClient = httpClientFactory.CreateClient("GatewayClient");
        _jwtTokenService = jwtTokenService;
        _authStateProvider = authStateProvider;
        _logger = logger;

        string baseUrl = configuration["Gateway:BaseUrl"] ?? "http://localhost:5001";
        _httpClient.BaseAddress = new Uri(baseUrl);
    }

    public async Task<TmdtProfileLoadResult> GetProfileAsync(CancellationToken ct = default)
    {
        try
        {
            using HttpRequestMessage request = await CreateRequestAsync(HttpMethod.Get, Endpoint);
            using HttpResponseMessage response = await _httpClient.SendAsync(request, ct);

            if (response.StatusCode == HttpStatusCode.Forbidden)
                return new TmdtProfileLoadResult(false, ErrorMessage: "Chỉ tài khoản chủ cửa hàng (Owner) mới được xem hồ sơ TMĐT.");
            if (response.StatusCode == HttpStatusCode.NotFound)
                return new TmdtProfileLoadResult(true, Profile: null);

            if (!response.IsSuccessStatusCode)
            {
                string body = await response.Content.ReadAsStringAsync(ct);
                return new TmdtProfileLoadResult(false, ErrorMessage: ExtractErrorMessage(body, (int)response.StatusCode));
            }

            LegalProfileDto? dto = await response.Content.ReadFromJsonAsync<LegalProfileDto>(GatewayJsonOptions, ct);
            return new TmdtProfileLoadResult(true, dto);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "TmdtProfileApiClient GET {Endpoint} failed", Endpoint);
            return new TmdtProfileLoadResult(false, ErrorMessage: "Không thể kết nối máy chủ để tải hồ sơ TMĐT.");
        }
    }

    public async Task<TmdtProfileSaveResult> SaveProfileAsync(SaveLegalProfileRequest payload, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(payload);
        try
        {
            using HttpRequestMessage request = await CreateRequestAsync(HttpMethod.Put, Endpoint, payload);
            using HttpResponseMessage response = await _httpClient.SendAsync(request, ct);

            if (response.IsSuccessStatusCode)
            {
                LegalProfileDto? dto = await response.Content.ReadFromJsonAsync<LegalProfileDto>(GatewayJsonOptions, ct);
                return new TmdtProfileSaveResult(true, dto);
            }

            string body = await response.Content.ReadAsStringAsync(ct);
            if (response.StatusCode == HttpStatusCode.Forbidden)
                return new TmdtProfileSaveResult(
                    Success: false,
                    ErrorMessage: "Chỉ tài khoản chủ cửa hàng (Owner) mới được lưu hồ sơ TMĐT.");
            if (response.StatusCode == HttpStatusCode.BadRequest)
            {
                (string? message, IReadOnlyDictionary<string, string>? errors) = ParseValidationError(body);
                return new TmdtProfileSaveResult(
                    Success: false,
                    ErrorMessage: message ?? "Dữ liệu hồ sơ pháp lý không hợp lệ.",
                    ValidationErrors: errors);
            }

            return new TmdtProfileSaveResult(
                Success: false,
                ErrorMessage: ExtractErrorMessage(body, (int)response.StatusCode));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "TmdtProfileApiClient PUT {Endpoint} failed", Endpoint);
            return new TmdtProfileSaveResult(false, ErrorMessage: "Không thể kết nối máy chủ để lưu hồ sơ TMĐT.");
        }
    }

    private async Task<HttpRequestMessage> CreateRequestAsync(HttpMethod method, string relativeUri, object? body = null)
    {
        string token = await MintUserTokenAsync();
        HttpRequestMessage request = new(method, relativeUri);
        request.Headers.Authorization = new AuthenticationHeaderValue(JwtBearerDefaults.AuthenticationScheme, token);
        if (body is not null)
            request.Content = JsonContent.Create(body, options: GatewayJsonOptions);
        return request;
    }

    private async Task<string> MintUserTokenAsync()
    {
        AuthenticationState authState = await _authStateProvider.GetAuthenticationStateAsync();
        ClaimsPrincipal user = authState.User;

        string? subValue = user.FindFirst("sub")?.Value;
        string? nameIdValue = user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(subValue, out Guid stableId) && !Guid.TryParse(nameIdValue, out stableId))
        {
            throw new InvalidOperationException(
                "Không xác định được danh tính người dùng hiện tại để gọi Gateway.");
        }

        string email = user.FindFirst("email")?.Value
            ?? user.FindFirst(ClaimTypes.Email)?.Value
            ?? "tenant@vanan.vn";

        string role = user.IsInRole("Owner")
            ? "Owner"
            : user.FindFirst(ClaimTypes.Role)?.Value
                ?? user.FindFirst("role")?.Value
                ?? "Staff";

        string? tenantIdStr = user.FindFirst("tenant_id")?.Value
            ?? user.FindFirst("TenantId")?.Value;
        Guid tenantId = Guid.TryParse(tenantIdStr, out Guid tid) ? tid : Guid.Empty;

        return _jwtTokenService.GenerateToken(stableId, email, role, tenantId);
    }

    private static (string? Message, IReadOnlyDictionary<string, string>? Errors) ParseValidationError(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return (null, null);

        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return (null, null);

            string? message = root.TryGetProperty("error", out JsonElement errProp) && errProp.ValueKind == JsonValueKind.String
                ? errProp.GetString()
                : null;

            Dictionary<string, string>? errors = null;
            if (root.TryGetProperty("errors", out JsonElement errorsProp) && errorsProp.ValueKind == JsonValueKind.Object)
            {
                errors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (JsonProperty prop in errorsProp.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.String)
                        errors[prop.Name] = prop.Value.GetString() ?? string.Empty;
                }
            }

            return (message, errors);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }

    private static string ExtractErrorMessage(string body, int statusCode)
    {
        if (!string.IsNullOrWhiteSpace(body))
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (string key in new[] { "error", "message", "detail", "title" })
                    {
                        if (doc.RootElement.TryGetProperty(key, out JsonElement prop)
                            && prop.ValueKind == JsonValueKind.String
                            && !string.IsNullOrWhiteSpace(prop.GetString()))
                        {
                            return prop.GetString()!;
                        }
                    }
                }
            }
            catch (JsonException)
            {
            }
        }

        return $"Yêu cầu không thành công (HTTP {statusCode}).";
    }
}
