using System.Net.Http.Json;

namespace VanAn.KhachLink.Services.Http;

/// <summary>
/// BREAKFAST COMBO BC2 (task_bc2 §4.2): combo API client — KhachLink gọi ShopERP
/// qua YARP route "shoperp/api/..." (1 ShopERP instance/tenant — pilot).
/// Endpoints: public templates + card status + customer combos + register purchase.
/// </summary>
public class ComboHttpService(IHttpClientFactory httpClientFactory, ILogger<ComboHttpService> logger)
{
    private readonly HttpClient _http = httpClientFactory.CreateClient("gateway");
    private readonly ILogger<ComboHttpService> _logger = logger;

    // ---------- DTOs (khớp CombosController anonymous JSON, camelCase) ----------

    public record ComboTemplateItem(
        Guid Id, string Name, string ProductName, Guid ProductId, Guid TenantId,
        int TotalUnits, decimal Price, int? MaxSales, int SoldCount, int? ExpiryDays,
        bool Available, bool SoldOut);

    public record ComboRedemptionItem(DateTime RedeemedAt, int Units, bool Reversed);

    public record ComboStatusResult(
        Guid ComboId, string TemplateName, string ProductName,
        int TotalUnits, int UnitsRemaining, decimal PaidPrice, string Status,
        DateTime? ExpiresAt, DateTime PurchasedAt, bool ShopOpen, string StatusUrl,
        List<ComboRedemptionItem> RecentRedemptions);

    public record MyComboItem(
        Guid ComboId, string AccessCode, string StatusUrl, string TemplateName,
        string ProductName, int TotalUnits, int UnitsRemaining, string Status,
        DateTime? ExpiresAt, DateTime PurchasedAt);

    public record PurchaseResult(
        Guid ComboId, string AccessCode, string StatusUrl, string Status, bool Existing);

    // ---------- Public templates (storefront + /combo-buy) ----------

    /// <summary>Template IsActive còn lượt — storefront section (rỗng → ẩn section).</summary>
    public async Task<List<ComboTemplateItem>> GetAvailableTemplatesAsync(CancellationToken ct = default)
    {
        try
        {
            var result = await _http.GetFromJsonAsync<List<ComboTemplateItem>>(
                "shoperp/api/public/combo-templates", ct);
            return result ?? new List<ComboTemplateItem>();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Combo: failed to load public templates");
            return new List<ComboTemplateItem>();
        }
    }

    /// <summary>Template cho /combo-buy — null khi 404 (ngừng bán / không tồn tại).</summary>
    public async Task<ComboTemplateItem?> GetTemplateAsync(Guid templateId, CancellationToken ct = default)
    {
        try
        {
            var response = await _http.GetAsync($"shoperp/api/public/combo-templates/{templateId}", ct);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<ComboTemplateItem>(ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Combo: failed to load template {TemplateId}", templateId);
            return null;
        }
    }

    // ---------- Public card status (/combo/{accessCode}) ----------

    /// <summary>Trạng thái thẻ public — null khi mã sai (404). Không PII.</summary>
    public async Task<ComboStatusResult?> GetStatusAsync(string accessCode, CancellationToken ct = default)
    {
        try
        {
            var response = await _http.GetAsync(
                $"shoperp/api/public/combos/{Uri.EscapeDataString(accessCode)}", ct);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<ComboStatusResult>(ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Combo: failed to load status {Code}", accessCode);
            return null;
        }
    }

    // ---------- Customer combos (MyCombosSection) ----------

    /// <summary>Combos của customer — X-Customer-Token; thiếu/sai token → rỗng.</summary>
    public async Task<List<MyComboItem>> GetMyCombosAsync(string? token, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(token)) return new List<MyComboItem>();
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "shoperp/api/customer/combos");
            request.Headers.Add("X-Customer-Token", token);
            var response = await _http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return new List<MyComboItem>();
            return await response.Content.ReadFromJsonAsync<List<MyComboItem>>(ct)
                ?? new List<MyComboItem>();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Combo: failed to load my combos");
            return new List<MyComboItem>();
        }
    }

    // ---------- Register purchase (register-before-QR) ----------

    /// <summary>Đăng ký combo cho order vừa tạo — PHẢI gọi trước khi khách thấy QR trả tiền.
    /// Idempotent theo orderId. null khi lỗi (hết lượt / server lỗi).</summary>
    public async Task<PurchaseResult?> RegisterPurchaseAsync(Guid templateId, Guid orderId,
        string? name, string? phone, CancellationToken ct = default)
    {
        try
        {
            var response = await _http.PostAsJsonAsync("shoperp/api/combo-purchases",
                new { templateId, orderId, name, phone }, ct);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Combo: purchase register failed {Status} for order {OrderId}",
                    (int)response.StatusCode, orderId);
                return null;
            }
            return await response.Content.ReadFromJsonAsync<PurchaseResult>(ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Combo: purchase register error for order {OrderId}", orderId);
            return null;
        }
    }
}
