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
                && (o.CustomerId == customerId || (deviceId != null && o.CustomerDeviceId == deviceId)))
            .OrderByDescending(o => o.CreatedAt)
            .Take(15)
            .Select(o => new
            {
                o.Id,
                o.CreatedAt,
                Items = o.Items.Select(i => new { i.ProductId, i.ProductName, i.Notes })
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
}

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