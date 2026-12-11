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

    // --- BC2: pending TTL + POS/public reads ---
    /// <summary>Đơn pending unpaid quá 24h (đơn bỏ dở chiếm lượt) → Expired + trả SoldCount về
    /// template. Lazy — chạy trong ListTemplates/CreatePurchase + endpoint reads. Trả số combo expired.</summary>
    Task<int> ExpirePendingAsync(DateTime utcNow, CancellationToken ct = default);
    /// <summary>Idempotency lookup theo order mua — register-purchase gọi lại trả combo cũ.</summary>
    Task<CustomerCombo?> FindByPurchaseOrderAsync(Guid purchaseOrderId, CancellationToken ct = default);
    /// <summary>Combo đã bán kèm tên/SĐT khách — POS /pos/combos admin list.</summary>
    Task<List<ComboCustomerInfo>> ListCombosAsync(int take = 100, CancellationToken ct = default);
    /// <summary>Tìm theo accessCode (raw hoặc QR URL) / SĐT / tên khách — fallback khi camera hỏng.</summary>
    Task<List<ComboCustomerInfo>> SearchCombosAsync(string query, int take = 10, CancellationToken ct = default);
    /// <summary>Trạng thái public theo accessCode — projection sạch PII + lần nhận gần (không PosUserId).</summary>
    Task<PublicComboStatusResult?> GetPublicStatusAsync(string accessCode, int recentTake = 5, CancellationToken ct = default);
    /// <summary>Combos của một customer — MyCombosSection (auth ở caller layer).</summary>
    Task<List<CustomerCombo>> ListByCustomerAsync(Guid customerId, CancellationToken ct = default);
}

public record ComboRedeemResult(Guid RedemptionId, Guid OrderId, int UnitsRemaining);

/// <summary>Combo + thông tin khách cho POS (join Customers — SĐT/tên không lưu trên combo).</summary>
public record ComboCustomerInfo(CustomerCombo Combo, string CustomerName, string CustomerPhone);

/// <summary>Lần nhận public-safe — KHÔNG PosUserId (mã nhân viên nội bộ).</summary>
public record ComboRedemptionEntry(DateTime RedeemedAt, int Units, bool Reversed);

public record PublicComboStatusResult(CustomerCombo Combo, IReadOnlyList<ComboRedemptionEntry> RecentRedemptions);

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
    {
        await ExpirePendingAsync(DateTime.UtcNow, ct); // BC2: đơn bỏ dở quá TTL trả lượt về template
        return await db.ComboTemplates
            .Where(t => t.TenantId == CurrentTenant && (includeInactive || t.IsActive))
            .OrderBy(t => t.Name)
            .ToListAsync(ct);
    }

    private async Task<ComboTemplate> RequireTemplateAsync(Guid templateId, CancellationToken ct)
        => await db.ComboTemplates.FirstOrDefaultAsync(t => t.Id == templateId && t.TenantId == CurrentTenant, ct)
           ?? throw new KeyNotFoundException($"Combo template {templateId} không tồn tại.");

    // ==================== PURCHASE + ACTIVATION ====================

    public async Task<CustomerCombo> CreatePurchaseAsync(Guid templateId, Guid customerId,
        Guid purchaseOrderId, CancellationToken ct = default)
    {
        var tenantId = CurrentTenant;
        // BC2: expire pending quá TTL trước — lượt bị đơn bỏ dở chiếm tự giải phóng trước guard.
        await ExpirePendingAsync(DateTime.UtcNow, ct);

        // T10: SoldCount++ atomic với guard — hết suất bán / ngừng bán / sai tenant → 0 rows.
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

    // ==================== BC2: PENDING TTL + POS/PUBLIC READS ====================

    /// <summary>Pending unpaid TTL — đơn bỏ dở sau QR (BC0-D: register-before-QR chiếm lượt trước).</summary>
    private static readonly TimeSpan PendingTtl = TimeSpan.FromHours(24);

    public async Task<int> ExpirePendingAsync(DateTime utcNow, CancellationToken ct = default)
    {
        var tenantId = CurrentTenant;
        var cutoff = utcNow - PendingTtl;
        var stale = await db.CustomerCombos
            .Where(c => c.TenantId == tenantId && c.Status == CustomerComboStatus.Pending
                        && c.CreatedAt < cutoff)
            .Select(c => new { c.Id, c.TemplateId })
            .ToListAsync(ct);
        if (stale.Count == 0) return 0;

        var expired = 0;
        foreach (var grp in stale.GroupBy(s => s.TemplateId))
        {
            var ids = grp.Select(s => s.Id).ToList();
            // Guard Status==Pending lần nữa — combo có thể vừa activate (payment confirm)
            // giữa select và update; chỉ row thật sự expired mới trừ SoldCount.
            var affected = await db.CustomerCombos
                .Where(c => ids.Contains(c.Id) && c.Status == CustomerComboStatus.Pending)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(c => c.Status, CustomerComboStatus.Expired)
                    .SetProperty(c => c.UpdatedAt, utcNow), ct);
            if (affected == 0) continue;
            await db.ComboTemplates
                .Where(t => t.Id == grp.Key && t.TenantId == tenantId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.SoldCount,
                        t => t.SoldCount > affected ? t.SoldCount - affected : 0), ct);
            expired += affected;
        }

        if (expired > 0)
            logger.LogInformation("Combo pending expire: {Count} combo quá {TtlHours}h unpaid → Expired, lượt trả về template",
                expired, PendingTtl.TotalHours);
        return expired;
    }

    public async Task<CustomerCombo?> FindByPurchaseOrderAsync(Guid purchaseOrderId, CancellationToken ct = default)
    {
        var combo = await db.CustomerCombos
            .FirstOrDefaultAsync(c => c.PurchaseOrderId == purchaseOrderId && c.TenantId == CurrentTenant, ct);
        if (combo != null && combo.RefreshExpiry(DateTime.UtcNow))
            await db.SaveChangesAsync(ct);
        return combo;
    }

    public async Task<List<ComboCustomerInfo>> ListCombosAsync(int take = 100, CancellationToken ct = default)
    {
        var tenantId = CurrentTenant;
        var rows = await db.CustomerCombos
            .Where(c => c.TenantId == tenantId)
            .OrderByDescending(c => c.CreatedAt)
            .Take(take)
            .Join(db.Customers, c => c.CustomerId, cu => cu.Id,
                (c, cu) => new { Combo = c, cu.FullName, cu.PhoneNumber })
            .ToListAsync(ct);
        var changed = false;
        foreach (var r in rows) changed |= r.Combo.RefreshExpiry(DateTime.UtcNow);
        if (changed) await db.SaveChangesAsync(ct);
        return rows.Select(r => new ComboCustomerInfo(r.Combo, r.FullName, r.PhoneNumber)).ToList();
    }

    public async Task<List<ComboCustomerInfo>> SearchCombosAsync(string query, int take = 10,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query)) return [];
        var tenantId = CurrentTenant;
        var code = ExtractAccessCode(query);
        var text = query.Trim();

        // AccessCode match trên SQL (không encrypted). Phone/name match client-side:
        // Customer.PhoneNumber là cột PII-encrypted (non-deterministic protector) — SQL
        // equality/Contains trên ciphertext không bao giờ match; decrypt xảy ra lúc materialize.
        var byCode = await db.CustomerCombos
            .Where(c => c.TenantId == tenantId && c.AccessCode == code)
            .ToListAsync(ct);
        var recent = await db.CustomerCombos
            .Where(c => c.TenantId == tenantId)
            .OrderByDescending(c => c.CreatedAt)
            .Take(200)
            .ToListAsync(ct);

        var all = byCode.Concat(recent).GroupBy(c => c.Id).Select(g => g.First()).ToList();
        var custIds = all.Select(c => c.CustomerId).Distinct().ToList();
        var custs = await db.Customers.AsNoTracking()
            .Where(c => custIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, ct);

        var rows = all
            .Where(c => c.AccessCode == code
                        || (custs.TryGetValue(c.CustomerId, out var cu)
                            && (cu.PhoneNumber.Contains(text, StringComparison.OrdinalIgnoreCase)
                                || cu.FullName.Contains(text, StringComparison.OrdinalIgnoreCase))))
            .OrderByDescending(c => c.CreatedAt)
            .Take(take)
            .ToList();
        var changed = false;
        foreach (var c in rows) changed |= c.RefreshExpiry(DateTime.UtcNow);
        if (changed) await db.SaveChangesAsync(ct);
        return rows.Select(c => new ComboCustomerInfo(c,
            custs.TryGetValue(c.CustomerId, out var cu) ? cu.FullName : string.Empty,
            custs.TryGetValue(c.CustomerId, out var cu2) ? cu2.PhoneNumber : string.Empty)).ToList();
    }

    public async Task<PublicComboStatusResult?> GetPublicStatusAsync(string accessCode, int recentTake = 5,
        CancellationToken ct = default)
    {
        var combo = await FindByAccessCodeAsync(accessCode, ct);
        if (combo == null) return null;
        var recent = await db.ComboRedemptions.AsNoTracking()
            .Where(r => r.CustomerComboId == combo.Id && r.Units > 0)
            .OrderByDescending(r => r.RedeemedAt)
            .Take(recentTake)
            .Select(r => new ComboRedemptionEntry(r.RedeemedAt, r.Units, r.IsReversed))
            .ToListAsync(ct);
        return new PublicComboStatusResult(combo, recent);
    }

    public async Task<List<CustomerCombo>> ListByCustomerAsync(Guid customerId, CancellationToken ct = default)
    {
        var combos = await db.CustomerCombos
            .Where(c => c.CustomerId == customerId && c.TenantId == CurrentTenant)
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync(ct);
        var changed = false;
        foreach (var c in combos) changed |= c.RefreshExpiry(DateTime.UtcNow);
        if (changed) await db.SaveChangesAsync(ct);
        return combos;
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
