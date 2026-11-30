using System.Net.Http.Json;
using System.Text.Json;

namespace VanAn.KhachLink.Services.Http;

/// <summary>
/// "Cửa hàng của tôi" (2026-11-28): HTTP client cho GET /api/customers/my-stores —
/// list tenant khách đã mua/tích điểm + số dư điểm per-tenant.
/// Headers: X-Customer-Token (ưu tiên — token-validated) + X-Customer-Device-Id
/// (guest fallback — pattern OrderHistory). Token hết hạn → retry deviceId-only
/// để guest-level data vẫn hiện. Fail-open: lỗi nào cũng trả list rỗng (section ẩn).
/// </summary>
public class MyStoresHttpService(IHttpClientFactory httpClientFactory, ILogger<MyStoresHttpService> logger)
{
    private readonly HttpClient _httpClient = httpClientFactory.CreateClient("gateway");
    private readonly ILogger<MyStoresHttpService> _logger = logger;

    private static readonly JsonSerializerOptions _jsonOpts = new() { PropertyNameCaseInsensitive = true };

    // 2026-11-28: cache 30s — Profile hero + MyStoresSection + LoyaltyCard cùng
    // gọi endpoint này; 1 fetch dùng chung cho cả 3 (scoped = per-app trong WASM).
    private MyStoresResult? _cache;
    private string? _cacheKey;
    private DateTime _cacheAt = DateTime.MinValue;
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(30);

    public async Task<MyStoresResult> GetMyStoresAsync(string? customerToken, string? customerDeviceId,
        CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(customerToken) && string.IsNullOrEmpty(customerDeviceId))
            return MyStoresResult.Empty;

        var key = $"{customerToken}|{customerDeviceId}";
        if (_cache != null && _cacheKey == key && DateTime.UtcNow - _cacheAt < CacheTtl)
            return _cache;

        var result = await FetchAsync(customerToken, customerDeviceId, ct);
        _cache = result;
        _cacheKey = key;
        _cacheAt = DateTime.UtcNow;
        return result;
    }

    private async Task<MyStoresResult> FetchAsync(string? customerToken, string? customerDeviceId,
        CancellationToken ct)
    {
        try
        {
            var result = await SendAsync(customerToken, customerDeviceId, ct);
            if (result == null && !string.IsNullOrEmpty(customerToken) && !string.IsNullOrEmpty(customerDeviceId))
            {
                // Token invalid/expired → retry guest-level (deviceId only)
                result = await SendAsync(null, customerDeviceId, ct);
            }
            return result ?? MyStoresResult.Empty;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error loading my-stores — section hides");
            return MyStoresResult.Empty;
        }
    }

    private async Task<MyStoresResult?> SendAsync(string? token, string? deviceId, CancellationToken ct)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/customers/my-stores");
        if (!string.IsNullOrEmpty(token)) req.Headers.Add("X-Customer-Token", token);
        if (!string.IsNullOrEmpty(deviceId)) req.Headers.Add("X-Customer-Device-Id", deviceId);

        var resp = await _httpClient.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode) return null;
        var data = await resp.Content.ReadFromJsonAsync<MyStoresResponse>(_jsonOpts, ct);
        if (data == null) return null;
        return new MyStoresResult(data.Stores ?? [], data.CustomerName, data.TotalPointBalance);
    }

    // === Response DTOs — mirror Gateway MyStoreDto / MyStoresResult ===

    /// <summary>2026-11-28: result gộp — stores + customerName + totalPointBalance
    /// (tổng điểm mọi tenant — fix "panel chỉ hiện điểm 1 cửa hàng").</summary>
    public sealed record MyStoresResult(
        IReadOnlyList<MyStoreItem> Stores,
        string? CustomerName,
        int TotalPointBalance)
    {
        public static readonly MyStoresResult Empty = new([], null, 0);
    }

    public class MyStoresResponse
    {
        public List<MyStoreItem> Stores { get; set; } = new();
        public string? CustomerName { get; set; }
        public int TotalPointBalance { get; set; }
    }

    public class MyStoreItem
    {
        public Guid TenantId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Slug { get; set; }
        public string? LogoUrl { get; set; }
        public int OrderCount { get; set; }
        public DateTime? LastOrderAt { get; set; }
        public decimal TotalSpent { get; set; }
        public int PointBalance { get; set; }
        public string Mode { get; set; } = "Silo";
        /// <summary>Takeaway flag — chỉ hiện nút "Đặt nhanh" khi tenant bật (2026-12-01).</summary>
        public bool TakeawayEnabled { get; set; }
    }
}
