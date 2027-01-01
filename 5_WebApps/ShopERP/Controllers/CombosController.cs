using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using VanAn.Shared.Domain;
using VanAn.Shared.Services;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Services;

namespace VanAn.ShopERP.Controllers;

/// <summary>
/// BREAKFAST COMBO MVP — BC2 (task_bc2 §4.2): combo API trên ShopERP, public qua
/// /shoperp/ YARP route (1 ShopERP instance/tenant — đủ pilot).
///
/// Endpoints:
/// - POST /api/combo-purchases — register-before-QR; idempotent theo orderId; paid-fallback
///   (race Tingee webhook nhanh) → activate ngay.
/// - GET  /api/public/combo-templates[/{id}] — storefront section + /combo-buy.
/// - GET  /api/public/combos/{accessCode} — thẻ khách: số dư/hạn/status + lần nhận gần.
///   KHÔNG trả SĐT/địa chỉ/PosUserId (T21/T22).
/// - GET  /api/customer/combos — X-Customer-Token → combos của customer (MyCombosSection).
///
/// Anonymous + rate-limit "combo-public"; customer endpoint auth qua ICustomerTokenService.
/// </summary>
[ApiController]
[AllowAnonymous]
public class CombosController(
    ShopERPDbContext db,
    IComboService combos,
    ICustomerTokenService customerTokens,
    IShopFeatureSettingsService featureSettings,
    IConfiguration configuration,
    VanAn.Shared.Domain.Common.ITenantProvider tenantProvider,
    ILogger<CombosController> logger) : ControllerBase
{
    public sealed record PurchaseRequest(Guid TemplateId, Guid OrderId, string? Name, string? Phone);
    public sealed record PurchaseResponse(Guid ComboId, string AccessCode, string StatusUrl,
        string Status, bool Existing);

    // ==================== PURCHASE (register-before-QR) ====================

    [HttpPost("api/combo-purchases")]
    [EnableRateLimiting("combo-public")]
    public async Task<IActionResult> RegisterPurchase([FromBody] PurchaseRequest req, CancellationToken ct = default)
    {
        EnsureTenantScope();
        if (req.TemplateId == Guid.Empty || req.OrderId == Guid.Empty)
            return BadRequest(new { error = "templateId và orderId là bắt buộc." });

        // Idempotent theo orderId — retry trả combo cũ, SoldCount không tăng lần 2 (T16).
        var existing = await combos.FindByPurchaseOrderAsync(req.OrderId, ct);
        if (existing != null)
            return Ok(ToPurchaseResponse(existing, existing: true));

        var template = await combos.GetTemplateAsync(req.TemplateId, ct);
        if (template == null || !template.IsActive)
            return NotFound(new { error = "Combo không tồn tại hoặc đã ngừng bán." });

        var customer = await FindOrCreateCustomerAsync(req.Name, req.Phone, ct);

        CustomerCombo combo;
        try
        {
            combo = await combos.CreatePurchaseAsync(req.TemplateId, customer.Id, req.OrderId, ct);
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { error = ex.Message });
        }

        // Paid-fallback: order có thể đã Paid trước khi đăng ký (Tingee webhook nhanh — T19).
        // Order chưa sync về SQLite thì bỏ qua — NATS PaymentConfirmed subscriber bắt sau.
        var order = await db.Orders.AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == req.OrderId, ct);
        if (order?.PaymentStatus == "Paid")
        {
            await combos.ActivateAfterPaymentAsync(req.OrderId, ct);
            combo = (await combos.GetComboAsync(combo.Id, ct)) ?? combo;
        }

        return Ok(ToPurchaseResponse(combo, existing: false));
    }

    // ==================== PUBLIC TEMPLATES (storefront + /combo-buy) ====================

    [HttpGet("api/public/combo-templates")]
    [EnableRateLimiting("combo-public")]
    public async Task<IActionResult> ListPublicTemplates(CancellationToken ct = default)
    {
        EnsureTenantScope();
        // ListTemplatesAsync chạy ExpirePending → lượt đơn bỏ dở tự giải phóng.
        var templates = await combos.ListTemplatesAsync(includeInactive: false, ct);
        var available = templates
            .Where(t => t.MaxSales == null || t.SoldCount < t.MaxSales)
            .ToList();
        var names = await ProductNamesAsync(available.Select(t => t.ProductId), ct);
        return Ok(available.Select(t => ToTemplateDto(t, names, available: true)));
    }

    [HttpGet("api/public/combo-templates/{id:guid}")]
    [EnableRateLimiting("combo-public")]
    public async Task<IActionResult> GetPublicTemplate(Guid id, CancellationToken ct = default)
    {
        EnsureTenantScope();
        var t = await combos.GetTemplateAsync(id, ct);
        if (t == null || !t.IsActive)
            return NotFound(new { soldOut = false });
        var soldOut = t.MaxSales.HasValue && t.SoldCount >= t.MaxSales.Value;
        var names = await ProductNamesAsync([t.ProductId], ct);
        return Ok(ToTemplateDto(t, names, available: !soldOut));
    }

    // ==================== PUBLIC CARD STATUS (/combo/{accessCode}) ====================

    [HttpGet("api/public/combos/{accessCode}")]
    [EnableRateLimiting("combo-public")]
    public async Task<IActionResult> GetPublicCombo(string accessCode, CancellationToken ct = default)
    {
        EnsureTenantScope();
        var result = await combos.GetPublicStatusAsync(accessCode, recentTake: 5, ct);
        if (result == null)
            return NotFound(new { error = "Mã thẻ không hợp lệ." });

        var combo = result.Combo;
        // "Quán đang mở" = kitchen workflow đang nhận order (không có business-hours concept — pilot).
        var shopOpen = await SafeShopOpenAsync(combo.TenantId.Value, ct);

        return Ok(new
        {
            comboId = combo.Id,
            templateName = combo.TemplateName,
            productName = combo.ProductName,
            totalUnits = combo.TotalUnits,
            unitsRemaining = combo.UnitsRemaining,
            paidPrice = combo.PaidPrice,
            status = combo.Status.ToString().ToLowerInvariant(),
            expiresAt = combo.ExpiresAt,
            purchasedAt = combo.CreatedAt,
            shopOpen,
            statusUrl = StatusUrl(combo.AccessCode),
            recentRedemptions = result.RecentRedemptions
                .Select(r => new { redeemedAt = r.RedeemedAt, units = r.Units, reversed = r.Reversed })
        });
    }

    // ==================== CUSTOMER COMBOS (MyCombosSection) ====================

    [HttpGet("api/customer/combos")]
    [EnableRateLimiting("combo-public")]
    public async Task<IActionResult> GetCustomerCombos(
        [FromHeader(Name = "X-Customer-Token")] string? token, CancellationToken ct = default)
    {
        var customerId = customerTokens.ValidateToken(token ?? "");
        if (!customerId.HasValue)
            return Unauthorized(new { error = "Token không hợp lệ hoặc đã hết hạn." });
        EnsureTenantScope();

        var list = await combos.ListByCustomerAsync(customerId.Value, ct);
        return Ok(list.Select(c => new
        {
            comboId = c.Id,
            accessCode = c.AccessCode,
            statusUrl = StatusUrl(c.AccessCode),
            templateName = c.TemplateName,
            productName = c.ProductName,
            totalUnits = c.TotalUnits,
            unitsRemaining = c.UnitsRemaining,
            status = c.Status.ToString().ToLowerInvariant(),
            expiresAt = c.ExpiresAt,
            purchasedAt = c.CreatedAt
        }));
    }

    // ==================== HELPERS ====================

    private Guid? _instanceTenantId;

    /// <summary>Anonymous public calls không có tenant_id claim → TenantId=Empty → mọi query
    /// filter theo tenant trả rỗng (bug: /combo-buy luôn "Hết combo"). Fallback tenant của
    /// instance (Seed:TenantId — model deploy 1 ShopERP/tenant). Authenticated calls giữ
    /// nguyên tenant của user (POS owner gọi cùng endpoint).</summary>
    private void EnsureTenantScope()
    {
        if (tenantProvider.HasTenant) return;
        _instanceTenantId ??= Guid.TryParse(configuration["Seed:TenantId"], out var id)
            ? id
            : Guid.Parse("00000000-0000-0000-0000-000000000001");
        tenantProvider.SetTenant(_instanceTenantId.Value);
    }

    /// <summary>Find-or-create guest Customer theo phone (reuse pattern POS guest checkout).
    /// PhoneNumber là cột PII-encrypted (non-deterministic) → so khớp client-side sau decrypt
    /// trên recent set giới hạn (pilot).</summary>
    private async Task<Customer> FindOrCreateCustomerAsync(string? name, string? phone, CancellationToken ct)
    {
        var cleanPhone = phone?.Trim() ?? string.Empty;
        if (cleanPhone.Length > 0)
        {
            // QC BUG-1: scope the decrypt-scan to the ambient tenant — ShopERPDbContext
            // has no global TenantId filter (shared demo DB hosts multiple tenants).
            var ambientTenantId = new TenantId(tenantProvider.TenantId);
            var recent = await db.Customers
                .Where(c => c.TenantId == ambientTenantId)
                .OrderByDescending(c => c.CreatedAt)
                .Take(500)
                .ToListAsync(ct);
            var found = recent.FirstOrDefault(c =>
                string.Equals(c.PhoneNumber, cleanPhone, StringComparison.Ordinal));
            if (found != null) return found;
        }

        var tenantId = new TenantId(tenantProvider.TenantId);
        var customer = new Customer(tenantId,
            string.IsNullOrWhiteSpace(name) ? "Khách combo" : name.Trim(),
            cleanPhone);
        customer.UpdateCustomerDetails(customer.FullName, cleanPhone, null, "Bronze", null, true);
        customer.MarkAsGuestStub(); // mergeable về account thật khi login sau này (T14)
        await db.Customers.AddAsync(customer, ct);
        await db.SaveChangesAsync(ct);
        return customer;
    }

    private async Task<Dictionary<Guid, string>> ProductNamesAsync(IEnumerable<Guid> ids, CancellationToken ct)
        => await db.Products.AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Name, ct);

    private object ToTemplateDto(ComboTemplate t, Dictionary<Guid, string> productNames, bool available)
        => new
        {
            id = t.Id,
            name = t.Name,
            productName = productNames.GetValueOrDefault(t.ProductId, string.Empty),
            productId = t.ProductId,
            tenantId = t.TenantId.Value,
            totalUnits = t.TotalUnits,
            price = t.Price,
            maxSales = t.MaxSales,
            soldCount = t.SoldCount,
            expiryDays = t.ExpiryDays,
            available,
            soldOut = !available
        };

    private PurchaseResponse ToPurchaseResponse(CustomerCombo combo, bool existing)
        => new(combo.Id, combo.AccessCode, StatusUrl(combo.AccessCode),
            combo.Status.ToString(), existing);

    /// <summary>Public base URL cho link thẻ/buy — precedent AssistantLink__PublicBaseUrl.</summary>
    private string StatusUrl(string accessCode)
    {
        var baseUrl = configuration["Combo:PublicBaseUrl"]
            ?? configuration["ExternalUrls:KhachLink"]
            ?? "https://shopai.timlathay.com";
        return $"{baseUrl.TrimEnd('/')}/combo/{accessCode}";
    }

    private async Task<bool> SafeShopOpenAsync(Guid tenantId, CancellationToken ct)
    {
        try
        {
            return await featureSettings.IsEnabledAsync(
                tenantId, nameof(ShopFeatureSettingsDto.Kitchen_Workflow_Enabled), ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Combo public status: shop-open flag lookup failed — defaulting open");
            return true;
        }
    }
}
