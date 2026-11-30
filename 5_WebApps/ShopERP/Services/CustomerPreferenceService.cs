using Microsoft.EntityFrameworkCore;
using VanAn.ShopERP.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;

namespace VanAn.ShopERP.Services;

/// <summary>
/// CAFE TAKE-AWAY W4 (SRS §12, FR-PM1/PM2, D8): preference memory — deterministic extraction
/// từ OrderItem.Notes (đã có sẵn "size, sugar level"), KHÔNG LLM v1.
/// - per-product note mới nhất (đơn gần nhất có note thắng)
/// - D8: note rỗng không xoá memory; confidence mờ theo streak đơn không-note gần nhất
///   (1 → medium, ≥2 → low)
/// - Tenant-scoped (query filter) — cross-tenant không lộ (FR-PM5)
/// </summary>
public class CustomerPreferenceService(ShopERPDbContext db)
{
    /// <summary>Trích xuất preference theo khách (CustomerId OR device — pattern CustomerOrdersController).</summary>
    public async Task<List<CustomerPreferenceDto>> GetPreferencesAsync(
        Guid tenantId, string? deviceId, Guid? customerId = null, CancellationToken ct = default)
    {
        var tenant = new TenantId(tenantId);
        var orders = await db.Orders
            .IgnoreQueryFilters()
            .Where(o => !o.IsDeleted
                && o.TenantId == tenant
                && ((customerId != null && o.CustomerId == customerId)
                    || (deviceId != null && o.CustomerDeviceId == deviceId)))
            .OrderByDescending(o => o.CreatedAt)
            .Take(15)
            .Select(o => new
            {
                o.Id,
                o.CreatedAt,
                // ItemNoteText = field UpdateItemNotes ghi (checkout + order sync dùng chung);
                // Notes fallback cho dữ liệu cũ ghi trực tiếp.
                Items = o.Items.Select(i => new { i.ProductId, i.ProductName, Notes = i.ItemNoteText ?? i.Notes })
            })
            .ToListAsync(ct);

        var result = new List<CustomerPreferenceDto>();
        foreach (var group in orders.SelectMany(o => o.Items).GroupBy(i => i.ProductId))
        {
            var productOrders = orders
                .Where(o => o.Items.Any(i => i.ProductId == group.Key))
                .ToList(); // đã newest-first

            string? memoryNote = null;
            int emptyStreak = 0;
            foreach (var o in productOrders)
            {
                var note = o.Items.First(i => i.ProductId == group.Key).Notes;
                if (string.IsNullOrWhiteSpace(note))
                {
                    emptyStreak++;
                    continue;
                }
                memoryNote = note; // note mới nhất có giá trị
                break;
            }
            if (memoryNote == null)
            {
                continue; // chưa có memory
            }

            string confidence = emptyStreak >= 2 ? "low" : emptyStreak >= 1 ? "medium" : "high";
            var first = group.First();
            result.Add(new CustomerPreferenceDto
            {
                ProductId = group.Key,
                ProductName = first.ProductName,
                LatestNote = memoryNote,
                OrderCount = group.Count(),
                LastOrderAt = productOrders.First().CreatedAt,
                Confidence = confidence
            });
        }

        return result;
    }

    /// <summary>W4-4 (FR-PM3): staff confirm trên board — copy preference note vào
    /// OrderItem.Notes của đơn HIỆN TẠI (không sửa đơn gốc). Replica-side write: note
    /// hiển thị trên card ngay + đơn này trở thành "lần trước" cho lần sau (vòng lặp tự học).</summary>
    public async Task ConfirmPreferenceNoteAsync(Guid orderItemId, string note, CancellationToken ct = default)
    {
        var item = await db.OrderItems.IgnoreQueryFilters().FirstOrDefaultAsync(i => i.Id == orderItemId, ct)
            ?? throw new InvalidOperationException($"OrderItem {orderItemId} không tồn tại");
        item.UpdateItemNotes(note, null);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>W4-4 (FR-PM3): số đơn của khách tại tenant → banner "đơn #N" trên board.</summary>
    public async Task<int> CountOrdersAsync(Guid tenantId, string? deviceId, Guid? customerId = null, CancellationToken ct = default)
    {
        var tenant = new TenantId(tenantId);
        return await db.Orders.IgnoreQueryFilters().CountAsync(o =>
            !o.IsDeleted && o.TenantId == tenant
            && ((customerId != null && o.CustomerId == customerId)
                || (deviceId != null && o.CustomerDeviceId == deviceId)), ct);
    }
}

/// <summary>W4-4 (FR-PM3): match order items với preferences — pure static, testable.
/// Item đã có note (khách vừa ghi ở đơn này) → bỏ qua, không ghi đè.</summary>
public static class PreferenceHintMatcher
{
    public static List<PreferenceMatch> Match(
        IEnumerable<(Guid ItemId, Guid ProductId, string Name, string? ExistingNote)> items,
        List<CustomerPreferenceDto> prefs)
    {
        var byProduct = prefs.ToDictionary(p => p.ProductId);
        return items
            .Where(i => string.IsNullOrWhiteSpace(i.ExistingNote) && byProduct.ContainsKey(i.ProductId))
            .Select(i =>
            {
                var p = byProduct[i.ProductId];
                return new PreferenceMatch(i.ItemId, i.ProductId, i.Name, p.LatestNote, p.Confidence);
            })
            .ToList();
    }
}

public record PreferenceMatch(Guid ItemId, Guid ProductId, string ProductName, string Note, string Confidence);

public class CustomerPreferenceDto
{
    public Guid ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string LatestNote { get; set; } = string.Empty;
    public int OrderCount { get; set; }
    public DateTime LastOrderAt { get; set; }
    /// <summary>D8: high (đơn gần nhất có note) · medium (1 đơn không-note) · low (≥2 liên tiếp).</summary>
    public string Confidence { get; set; } = "high";
}