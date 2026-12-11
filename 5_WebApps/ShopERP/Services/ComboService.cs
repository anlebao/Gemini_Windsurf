using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Security.Cryptography;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.ShopERP.Infrastructure;

namespace VanAn.ShopERP.Services;

/// <summary>
/// BREAKFAST COMBO MVP — BC1 (SRS_Breakfast_Combo_MVP_v1.0, task_bc1).
/// Ledger gói suất ăn trả trước trên ShopERP SQLite (ownership D2 — redeem atomic cùng DB với order).
///
/// Invariants:
/// - Số dư không bao giờ âm — decrement atomic bằng UPDATE ... WHERE UnitsRemaining >= units (T4)
/// - Retry không trừ lặp — (TenantId, IdempotencyKey) unique + PurchaseOrderId unique (T5/T9/T13)
/// - Quét QR chỉ đọc — trừ suất chỉ qua RedeemAsync với POS auth (caller layer)
/// - Snapshot điều khoản lúc mua — template sửa/xoá sau không ảnh hưởng combo đã bán (T8)
/// - Multi-tenant: ShopERP SQLite là per-tenant file, nhưng mọi query vẫn filter TenantId
///   explicit (defense-in-depth — test T3c)
/// </summary>
public interface IComboService
{
    // --- Template (admin /pos/combos) ---
    Task<ComboTemplate> CreateTemplateAsync(string name, Guid productId, int totalUnits, decimal price,
        int? maxSales, int? expiryDays, CancellationToken ct = default);
    Task<ComboTemplate> UpdateTemplateAsync(Guid templateId, string name, Guid productId, int totalUnits,
        decimal price, int? maxSales, int? expiryDays, CancellationToken ct = default);
    Task<ComboTemplate> SetTemplateActiveAsync(Guid templateId, bool isActive, CancellationToken ct = default);
    Task<ComboTemplate?> GetTemplateAsync(Guid templateId, CancellationToken ct = default);
    Task<List<ComboTemplate>> ListTemplatesAsync(bool includeInactive = false, CancellationToken ct = default);

    // --- Purchase + activation ---
    /// <summary>Tạo CustomerCombo Pending anchor vào order mua; +SoldCount atomic (MaxSales guard — T10).</summary>
    Task<CustomerCombo> CreatePurchaseAsync(Guid templateId, Guid customerId, Guid purchaseOrderId, CancellationToken ct = default);
    /// <summary>Activate combo khi order → Paid. Idempotent theo PurchaseOrderId — mọi trigger (Tingee
    /// OrderPaymentConfirmed subscriber, manual POS confirm) converge vào đây (T9/T13).</summary>
    Task<bool> ActivateAfterPaymentAsync(Guid purchaseOrderId, CancellationToken ct = default);

    // --- Redeem (POS /pos/combo-redeem) ---
    /// <summary>Trừ suất atomic + tạo order kitchen flag PaidByCombo. Retry cùng key → kết quả cũ (T5).</summary>
    Task<ComboRedeemResult> RedeemAsync(string accessCode, int units, Guid posUserId, string idempotencyKey,
        CancellationToken ct = default);
    /// <summary>Hoàn lượt quét nhầm gần nhất — chỉ người/ca thực hiện (T6/T7).</summary>
    Task ReverseLastRedemptionAsync(Guid customerComboId, Guid posUserId, CancellationToken ct = default);

    // --- Card ops ---
    /// <summary>POS lookup theo AccessCode (sau khi bóc từ QR URL). Refresh expiry lazy.</summary>
    Task<CustomerCombo?> FindByAccessCodeAsync(string accessCode, CancellationToken ct = default);
    Task<CustomerCombo?> GetComboAsync(Guid customerComboId, CancellationToken ct = default);
    Task<CustomerCombo> LockCardAsync(Guid customerComboId, CancellationToken ct = default);
    /// <summary>Cấp mã mới — mã cũ chết ngay, số dư giữ (T11). Trả combo để caller lấy AccessCode mới.</summary>
    Task<CustomerCombo> ReissueCardAsync(Guid customerComboId, CancellationToken ct = default);
}

public record ComboRedeemResult(Guid RedemptionId, Guid OrderId, int UnitsRemaining);

public class ComboService(ShopERPDbContext db, ITenantProvider tenant, ILogger<ComboService> logger) : IComboService
{
    private TenantId CurrentTenant => new(tenant.TenantId);

    // ==================== TEMPLATE ====================

    public async Task<ComboTemplate> CreateTemplateAsync(string name, Guid productId, int totalUnits,
        decimal price, int? maxSales, int? expiryDays, CancellationToken ct = default)
    {
        var template = new ComboTemplate(CurrentTenant, name, productId, totalUnits, price, maxSales, expiryDays);
        db.ComboTemplates.Add(template);
        await db.SaveChangesAsync(ct);
        return template;
    }

    public async Task<ComboTemplate> UpdateTemplateAsync(Guid templateId, string name, Guid productId,
        int totalUnits, decimal price, int? maxSales, int? expiryDays, CancellationToken ct = default)
    {
        var template = await RequireTemplateAsync(templateId, ct);
        // ExecuteUpdate trong CreatePurchaseAsync bypass change tracker → SoldCount của entity
        // tracked có thể stale. Reload trước khi domain check "đã bán → không sửa" (T8).
        await db.Entry(template).ReloadAsync(ct);
        template.Update(name, productId, totalUnits, price, maxSales, expiryDays);
        await db.SaveChangesAsync(ct);
        return template;
    }

    public async Task<ComboTemplate> SetTemplateActiveAsync(Guid templateId, bool isActive, CancellationToken ct = default)
    {
        var template = await RequireTemplateAsync(templateId, ct);
        template.SetActive(isActive);
        await db.SaveChangesAsync(ct);
        return template;
    }

    public async Task<ComboTemplate?> GetTemplateAsync(Guid templateId, CancellationToken ct = default)
        => await db.ComboTemplates.FirstOrDefaultAsync(t => t.Id == templateId && t.TenantId == CurrentTenant, ct);

    public async Task<List<ComboTemplate>> ListTemplatesAsync(bool includeInactive = false, CancellationToken ct = default)
        => await db.ComboTemplates
            .Where(t => t.TenantId == CurrentTenant && (includeInactive || t.IsActive))
            .OrderBy(t => t.Name)
            .ToListAsync(ct);

    private async Task<ComboTemplate> RequireTemplateAsync(Guid templateId, CancellationToken ct)
        => await db.ComboTemplates.FirstOrDefaultAsync(t => t.Id == templateId && t.TenantId == CurrentTenant, ct)
           ?? throw new KeyNotFoundException($"Combo template {templateId} không tồn tại.");

    // ==================== PURCHASE + ACTIVATION ====================

    public async Task<CustomerCombo> CreatePurchaseAsync(Guid templateId, Guid customerId,
        Guid purchaseOrderId, CancellationToken ct = default)
    {
        // T10: SoldCount++ atomic với guard — hết suất bán / ngừng bán / sai tenant → 0 rows.
        var tenantId = CurrentTenant;
        var sold = await db.ComboTemplates
            .Where(t => t.Id == templateId && t.TenantId == tenantId && t.IsActive
                        && (t.MaxSales == null || t.SoldCount < t.MaxSales))
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.SoldCount, t => t.SoldCount + 1), ct);
        if (sold == 0)
            throw new InvalidOperationException("Combo đã hết lượt bán hoặc ngừng bán.");

        var template = await db.ComboTemplates.AsNoTracking()
            .FirstAsync(t => t.Id == templateId && t.TenantId == tenantId, ct);

        // snapshot product name — loose FK, product có thể không còn (vẫn bán được theo snapshot)
        var productName = await db.Products.AsNoTracking()
            .Where(p => p.Id == template.ProductId)
            .Select(p => p.Name)
            .FirstOrDefaultAsync(ct) ?? string.Empty;

        var combo = new CustomerCombo(tenantId, customerId, template, purchaseOrderId,
            productName, NewAccessCode());
        db.CustomerCombos.Add(combo);
        await db.SaveChangesAsync(ct);
        return combo;
    }

    public async Task<bool> ActivateAfterPaymentAsync(Guid purchaseOrderId, CancellationToken ct = default)
    {
        // T9/T13: mọi trigger (Tingee event, manual confirm, retry) converge — idempotent.
        var pending = await db.CustomerCombos
            .Where(c => c.PurchaseOrderId == purchaseOrderId && c.Status == CustomerComboStatus.Pending)
            .ToListAsync(ct);
        if (pending.Count == 0) return false;

        foreach (var combo in pending) combo.Activate();
        await db.SaveChangesAsync(ct);
        return true;
    }

    // ==================== REDEEM ====================

    public async Task<ComboRedeemResult> RedeemAsync(string accessCode, int units, Guid posUserId,
        string idempotencyKey, CancellationToken ct = default)
    {
        if (units <= 0) throw new ArgumentException("Units must be > 0.", nameof(units));
        if (string.IsNullOrWhiteSpace(accessCode)) throw new ArgumentException("AccessCode is required.", nameof(accessCode));
        if (string.IsNullOrWhiteSpace(idempotencyKey)) throw new ArgumentException("IdempotencyKey is required.", nameof(idempotencyKey));

        var tenantId = CurrentTenant;
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var combo = await db.CustomerCombos
            .FirstOrDefaultAsync(c => c.AccessCode == accessCode.Trim() && c.TenantId == tenantId, ct)
            ?? throw new KeyNotFoundException("Mã thẻ không hợp lệ.");

        // T5: replay — cùng key đã xử lý → trả kết quả cũ, không trừ lại.
        var prior = await db.ComboRedemptions
            .FirstOrDefaultAsync(r => r.CustomerComboId == combo.Id && r.IdempotencyKey == idempotencyKey.Trim(), ct);
        if (prior != null)
            return new ComboRedeemResult(prior.Id, prior.OrderId ?? Guid.Empty, combo.UnitsRemaining);

        // T3b: lazy expiry transition — quá hạn → Expired + từ chối.
        if (combo.RefreshExpiry(DateTime.UtcNow))
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            throw new InvalidOperationException("Combo đã hết hạn sử dụng.");
        }
        if (combo.Status == CustomerComboStatus.Locked)
            throw new InvalidOperationException("Thẻ combo đang bị khoá.");
        if (combo.Status != CustomerComboStatus.Active)
            throw new InvalidOperationException($"Combo không khả dụng (trạng thái {combo.Status}).");

        // T4: atomic decrement — UPDATE chỉ thành công khi đủ suất + Active + chưa hạn.
        // SQLite serializes writes → race suất cuối: đúng 1 UPDATE affected.
        var now = DateTime.UtcNow;
        var affected = await db.CustomerCombos
            .Where(c => c.Id == combo.Id && c.TenantId == tenantId
                        && c.Status == CustomerComboStatus.Active
                        && c.UnitsRemaining >= units
                        && (c.ExpiresAt == null || c.ExpiresAt > now))
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.UnitsRemaining, c => c.UnitsRemaining - units)
                .SetProperty(c => c.Status,
                    c => c.UnitsRemaining - units <= 0 ? CustomerComboStatus.Exhausted : c.Status)
                .SetProperty(c => c.UpdatedAt, now), ct);
        if (affected == 0)
            throw new InvalidOperationException("Không đủ suất còn lại.");

        // Đồng bộ tracked entity (ExecuteUpdate bypass change tracker).
        combo.ApplyRedeemedUnits(units);

        // Order kitchen trước — món chạy qua luồng POS/kitchen quen thuộc, flag PaidByCombo.
        var order = Order.Create(Guid.NewGuid(), tenantId, combo.CustomerId, []);
        order.SetSourceType("pos");
        order.SetPaidByCombo(combo.Id);
        order.ConfirmPayment($"COMBO-{combo.Id:N}", "COMBO");
        var item = OrderItem.Create(Guid.NewGuid(), tenantId, order.Id, combo.ProductId,
            units, unitPrice: 0m, productName: combo.ProductName, vatRate: 0m);
        order.Items.Add(item);

        var redemption = new ComboRedemption(tenantId, combo.Id, units, posUserId, idempotencyKey,
            orderId: order.Id);
        db.ComboRedemptions.Add(redemption);
        db.Orders.Add(order);

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        logger.LogInformation("Combo redeem: combo {ComboId} -{Units} suất, còn {Remaining}, order {OrderId}",
            combo.Id, units, combo.UnitsRemaining, order.Id);
        return new ComboRedeemResult(redemption.Id, order.Id, combo.UnitsRemaining);
    }

    public async Task ReverseLastRedemptionAsync(Guid customerComboId, Guid posUserId, CancellationToken ct = default)
    {
        var tenantId = CurrentTenant;
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var combo = await db.CustomerCombos
            .FirstOrDefaultAsync(c => c.Id == customerComboId && c.TenantId == tenantId, ct)
            ?? throw new KeyNotFoundException("Combo không tồn tại.");

        var last = await db.ComboRedemptions
            .Where(r => r.CustomerComboId == customerComboId && r.Units > 0 && !r.IsReversed)
            .OrderByDescending(r => r.RedeemedAt)
            .FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("Không có lượt nhận nào để hoàn.");

        // T7: chỉ người/ca đã quét mới được hoàn — tránh nhân viên khác sửa sai lộ.
        if (last.PosUserId != posUserId)
            throw new InvalidOperationException("Chỉ nhân viên đã thực hiện lượt quét mới được hoàn.");

        last.MarkReversed();
        combo.RestoreUnits(last.Units);
        db.ComboRedemptions.Add(new ComboRedemption(tenantId, combo.Id, -last.Units, posUserId,
            $"REV-{last.Id:N}", reversalOfId: last.Id));

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        logger.LogInformation("Combo reversal: redemption {RedemptionId} hoàn {Units} suất cho combo {ComboId}",
            last.Id, last.Units, combo.Id);
    }

    // ==================== CARD OPS ====================

    public async Task<CustomerCombo?> FindByAccessCodeAsync(string accessCode, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(accessCode)) return null;
        // Bóc code từ QR URL /combo/{code} — chấp nhận cả raw code lẫn full URL.
        var code = ExtractAccessCode(accessCode);
        var combo = await db.CustomerCombos
            .FirstOrDefaultAsync(c => c.AccessCode == code && c.TenantId == CurrentTenant, ct);
        if (combo != null && combo.RefreshExpiry(DateTime.UtcNow))
            await db.SaveChangesAsync(ct);
        return combo;
    }

    public async Task<CustomerCombo?> GetComboAsync(Guid customerComboId, CancellationToken ct = default)
    {
        var combo = await db.CustomerCombos
            .FirstOrDefaultAsync(c => c.Id == customerComboId && c.TenantId == CurrentTenant, ct);
        if (combo != null && combo.RefreshExpiry(DateTime.UtcNow))
            await db.SaveChangesAsync(ct);
        return combo;
    }

    public async Task<CustomerCombo> LockCardAsync(Guid customerComboId, CancellationToken ct = default)
    {
        var combo = await db.CustomerCombos
            .FirstOrDefaultAsync(c => c.Id == customerComboId && c.TenantId == CurrentTenant, ct)
            ?? throw new KeyNotFoundException("Combo không tồn tại.");
        combo.Lock();
        await db.SaveChangesAsync(ct);
        return combo;
    }

    public async Task<CustomerCombo> ReissueCardAsync(Guid customerComboId, CancellationToken ct = default)
    {
        var combo = await db.CustomerCombos
            .FirstOrDefaultAsync(c => c.Id == customerComboId && c.TenantId == CurrentTenant, ct)
            ?? throw new KeyNotFoundException("Combo không tồn tại.");
        combo.ReissueAccessCode(NewAccessCode());
        await db.SaveChangesAsync(ct);
        return combo;
    }

    // ==================== HELPERS ====================

    /// <summary>Opaque URL-safe code — CSPRNG 16 bytes → 32 hex chars (Guid "N" tương đương).</summary>
    private static string NewAccessCode()
        => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    /// <summary>Chấp nhận raw code hoặc URL chứa /combo/{code} — QR encode URL, POS bóc ra.</summary>
    private static string ExtractAccessCode(string raw)
    {
        var code = raw.Trim();
        const string marker = "/combo/";
        var idx = code.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx >= 0)
        {
            code = code[(idx + marker.Length)..];
            var q = code.IndexOfAny(['?', '#', '/']);
            if (q >= 0) code = code[..q];
        }
        return code;
    }
}
