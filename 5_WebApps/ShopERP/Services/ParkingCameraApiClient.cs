using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Components.Authorization;
using VanAn.CoreHub.Services;
using UserRole = VanAn.Shared.Domain.Aggregates.UserAggregate.UserRole;

namespace VanAn.ShopERP.Services
{
    /// <summary>A5: interface để mock trong bUnit test.</summary>
    public interface IParkingCameraApiClient
    {
        Task<List<CameraProviderDto>> GetProvidersAsync(CancellationToken ct = default);
        Task<List<ParkingCameraDto>> GetCamerasAsync(CancellationToken ct = default);
        Task<ParkingCameraDto?> GetCameraAsync(Guid id, CancellationToken ct = default);
        Task<ParkingCameraDto?> CreateAsync(ParkingCameraUpsertDto req, CancellationToken ct = default);
        Task<ParkingCameraDto?> UpdateAsync(Guid id, ParkingCameraUpsertDto req, CancellationToken ct = default);
        Task DisableAsync(Guid id, CancellationToken ct = default);
        Task<CameraTestResultDto?> TestAsync(Guid id, CancellationToken ct = default);
    }

    /// <summary>
    /// A5: ShopERP client cho Gateway Parking Camera API (/api/parking/*).
    /// Mint JWT giữ role THẬT (Owner) — copy pattern GuardApiClient.
    /// </summary>
    public sealed class ParkingCameraApiClient : IParkingCameraApiClient
    {
        private readonly HttpClient _httpClient;
        private readonly IJwtTokenService _jwtTokenService;
        private readonly AuthenticationStateProvider _authStateProvider;
        private readonly ILogger<ParkingCameraApiClient> _logger;

        private static readonly JsonSerializerOptions GatewayJsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
        };

        public ParkingCameraApiClient(
            IHttpClientFactory httpClientFactory,
            IConfiguration configuration,
            IJwtTokenService jwtTokenService,
            AuthenticationStateProvider authStateProvider,
            ILogger<ParkingCameraApiClient> logger)
        {
            _httpClient = httpClientFactory.CreateClient("GatewayClient");
            _jwtTokenService = jwtTokenService;
            _authStateProvider = authStateProvider;
            _logger = logger;
            _httpClient.BaseAddress = new Uri(configuration["Gateway:BaseUrl"] ?? "http://localhost:5001");
        }

        private async Task<string> MintUserTokenAsync()
        {
            var authState = await _authStateProvider.GetAuthenticationStateAsync();
            var user = authState.User;

            var userIdStr = user.FindFirst("sub")?.Value
                ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value
                ?? Guid.NewGuid().ToString();
            var userId = Guid.TryParse(userIdStr, out var id) ? id : Guid.NewGuid();

            var email = user.FindFirst("email")?.Value
                ?? user.FindFirst(ClaimTypes.Email)?.Value
                ?? "owner@vanan.vn";

            var roleStr = user.FindFirst(ClaimTypes.Role)?.Value
                ?? user.FindFirst("role")?.Value
                ?? "Owner";

            var tenantStr = user.FindFirst("tenant_id")?.Value
                ?? user.FindFirst("TenantId")?.Value
                ?? Guid.Empty.ToString();
            var tenantId = Guid.TryParse(tenantStr, out var tid) ? tid : Guid.Empty;

            if (tenantId == Guid.Empty)
                _logger.LogWarning("MintUserTokenAsync: tenant_id claim missing");

            if (Enum.TryParse<UserRole>(roleStr, out var roleEnum))
                return _jwtTokenService.GenerateToken(userId, email, roleEnum, tenantId);
            return _jwtTokenService.GenerateToken(userId, email, roleStr, tenantId);
        }

        private async Task<HttpRequestMessage> CreateRequestAsync(HttpMethod method, string relativeUri, object? body = null)
        {
            var token = await MintUserTokenAsync();
            var request = new HttpRequestMessage(method, relativeUri);
            request.Headers.Authorization = new AuthenticationHeaderValue(JwtBearerDefaults.AuthenticationScheme, token);
            if (body != null)
                request.Content = JsonContent.Create(body, options: GatewayJsonOptions);
            return request;
        }

        private async Task<T?> SendAndReadAsync<T>(HttpRequestMessage request, CancellationToken ct)
        {
            var response = await _httpClient.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<T>(GatewayJsonOptions, ct);
        }

        public async Task<List<CameraProviderDto>> GetProvidersAsync(CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Get, "api/parking/providers");
            return await SendAndReadAsync<List<CameraProviderDto>>(req, ct) ?? new();
        }

        public async Task<List<ParkingCameraDto>> GetCamerasAsync(CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Get, "api/parking/cameras");
            return await SendAndReadAsync<List<ParkingCameraDto>>(req, ct) ?? new();
        }

        public async Task<ParkingCameraDto?> GetCameraAsync(Guid id, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Get, $"api/parking/cameras/{id}");
            return await SendAndReadAsync<ParkingCameraDto>(req, ct);
        }

        public async Task<ParkingCameraDto?> CreateAsync(ParkingCameraUpsertDto reqDto, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Post, "api/parking/cameras", reqDto);
            return await SendAndReadAsync<ParkingCameraDto>(req, ct);
        }

        public async Task<ParkingCameraDto?> UpdateAsync(Guid id, ParkingCameraUpsertDto reqDto, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Put, $"api/parking/cameras/{id}", reqDto);
            return await SendAndReadAsync<ParkingCameraDto>(req, ct);
        }

        public async Task DisableAsync(Guid id, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Post, $"api/parking/cameras/{id}/disable");
            await SendAndReadAsync<object>(req, ct);
        }

        public async Task<CameraTestResultDto?> TestAsync(Guid id, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Post, $"api/parking/cameras/{id}/test");
            return await SendAndReadAsync<CameraTestResultDto>(req, ct);
        }
    }

    // === DTOs (khớp Gateway camelCase; Transport/enum dạng string) ===

    public class ParkingCameraDto
    {
        public Guid Id { get; set; }
        public string GateCode { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string ProviderId { get; set; } = "";
        public string Transport { get; set; } = "";
        public string Endpoint { get; set; } = "";
        public string? SnapshotUrlTemplate { get; set; }
        public int? ChannelId { get; set; }
        public bool HasUsername { get; set; }
        public bool HasPassword { get; set; }
        public bool IsEnabled { get; set; }
        public DateTime? LastHealthAt { get; set; }
        public bool? LastHealthOk { get; set; }
        public string? LastErrorCode { get; set; }
    }

    public class CameraProviderDto
    {
        public string ProviderId { get; set; } = "";
        public string ProviderName { get; set; } = "";
        public CameraCapabilitiesDto? Capabilities { get; set; }
    }

    public class CameraCapabilitiesDto
    {
        public bool SupportsSnapshot { get; set; }
        public bool SupportsRtsp { get; set; }
        public bool SupportsOnvif { get; set; }
        public bool SupportsPtz { get; set; }
        public bool SupportsEventPush { get; set; }
        public bool RequiresCloudAccount { get; set; }
        public int MaxConcurrentStreams { get; set; }
        public int SnapshotLatencyMs { get; set; }
        public string Transport { get; set; } = "";
    }

    public class CameraTestResultDto
    {
        public bool Reachable { get; set; }
        public bool SnapshotOk { get; set; }
        public int LatencyMs { get; set; }
        public string? ErrorCode { get; set; }
        public string? PreviewUrl { get; set; }
    }

    /// <summary>Create/update payload — Password null khi để trống (giữ nguyên server-side).</summary>
    public class ParkingCameraUpsertDto
    {
        public string GateCode { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string ProviderId { get; set; } = "";
        public string Transport { get; set; } = "gatewayDirect";
        public string Endpoint { get; set; } = "";
        public string? SnapshotUrlTemplate { get; set; }
        public int? ChannelId { get; set; }
        public string? Username { get; set; }
        public string? Password { get; set; }
    }
}
