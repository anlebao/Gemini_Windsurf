using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.SystemSettingAggregate;
using VanAn.Shared.Domain.Common;

namespace VanAn.ShopERP.Modules.Crm;

/// <summary>
/// CRM-2 (master plan D2/D3): auto-tag counts + saved segments.
///
/// Data store: ShopERP per-tenant SQLite qua <see cref="IVanAnDbContext"/>
/// (đăng ký sẵn ở Program.cs → ShopERPDbContext). Base filter giống
/// CustomerRepository.GetBySegmentAsync: !IsDeleted &amp;&amp; IsActive; tenant
/// filter tường minh khi <see cref="ITenantProvider.HasTenant"/> (INV-02).
///
/// Saved segments: KHÔNG entity mới — mỗi segment = 1 row SystemSetting
/// Key = "crm.segment.{guid}", Value = JSON {"name", "criteria"}.
/// Giới hạn SystemSetting: Key ≤100 chars, Value ≤500 chars → name ≤80 chars,
/// serialize criteria bỏ null/default để payload gọn.
/// </summary>
public class CrmSegmentService(
    IVanAnDbContext db,
    ITenantProvider tenantProvider,
    ILogger<CrmSegmentService> logger) : ICrmSegmentService
{
    // Tag keys — dùng chung giữa service và CRM-5 chips.
    public const string TagNew = "new";
    public const string TagVip = "vip";
    public const string TagLoyal = "loyal";
    public const string TagAtRisk = "at_risk";
    public const string TagDormant = "dormant";
    public const string TagBirthday = "birthday";

    /// <summary>"loyal" proxy threshold — visit-count không có trên Customer/criteria (D2 note).</summary>
    public const decimal LoyalTotalSpentThreshold = 2_000_000m;

    private const string SegmentKeyPrefix = "crm.segment.";
    private const int MaxSegmentNameLength = 80;
    private const int MaxSegmentPayloadLength = 500; // SystemSetting.Value cap

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
        Converters = { new JsonStringEnumConverter<IdentityLevel>() }
    };

    private static readonly (string Key, string Label)[] AutoTagDefs =
    [
        (TagNew, "Khách mới"),
        (TagVip, "VIP"),
        (TagLoyal, "Trung thành"),
        (TagAtRisk, "Sắp mất"),
        (TagDormant, "Ngủ đông"),
        (TagBirthday, "Sinh nhật tháng này"),
    ];

    // === Auto tags (D2) ===

    public async Task<IReadOnlyList<SegmentCount>> GetAutoTagCountsAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var counts = new List<SegmentCount>(AutoTagDefs.Length);
        foreach (var (key, label) in AutoTagDefs)
        {
            var query = BuildTagQuery(key, now);
            var count = query is null ? 0 : await query.CountAsync(ct);
            counts.Add(new SegmentCount(key, label, count));
        }
        return counts;
    }

    public CustomerSegmentCriteria? GetCriteriaForTag(string tagKey)
    {
        var now = DateTime.UtcNow;
        return tagKey switch
        {
            // Pipeline: LastOrderAfter → LastOrderDate >=; LastOrderBefore → <=. Khớp count.
            TagAtRisk => new CustomerSegmentCriteria(
                LastOrderAfter: now.AddDays(-90),
                LastOrderBefore: now.AddDays(-30)),
            TagDormant => new CustomerSegmentCriteria(LastOrderBefore: now.AddDays(-90)),
            TagBirthday => new CustomerSegmentCriteria(BirthdayMonth: now.Month),
            // "loyal" dùng proxy TotalSpent nên biểu diễn được exact.
            TagLoyal => new CustomerSegmentCriteria(MinTotalSpent: LoyalTotalSpentThreshold),
            // "new": criteria không có CreatedAt. "vip": CustomerTier là single-value
            // equality — không express được Gold OR Platinum. → CRM-5 dùng
            // GetCustomersByTagAsync hoặc disable chip.
            _ => null
        };
    }

    public async Task<IReadOnlyList<Customer>> GetCustomersByTagAsync(string tagKey, CancellationToken ct = default)
    {
        var query = BuildTagQuery(tagKey, DateTime.UtcNow);
        if (query is null)
            return Array.Empty<Customer>();

        return await query.AsNoTracking()
            .OrderBy(c => c.FullName)
            .ToListAsync(ct);
    }

    // === Saved segments (D3 — SystemSetting KV, no new entity) ===

    public async Task<IReadOnlyList<SavedSegment>> GetSavedSegmentsAsync(CancellationToken ct = default)
    {
        var tid = CurrentSegmentTenant();
        var rows = await db.SystemSettings
            .AsNoTracking()
            .Where(s => !s.IsDeleted && s.TenantId == tid && s.Key.StartsWith(SegmentKeyPrefix))
            .ToListAsync(ct);

        var segments = new List<SavedSegment>(rows.Count);
        foreach (var row in rows)
        {
            if (!Guid.TryParse(row.Key[SegmentKeyPrefix.Length..], out var id))
                continue;

            var payload = TryDeserialize(row.Value);
            if (payload is null)
            {
                logger.LogWarning("Skipping malformed CRM segment row {Key}", row.Key);
                continue;
            }
            segments.Add(new SavedSegment(id, payload.Name, payload.Criteria));
        }
        return segments.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<SavedSegment> SaveSegmentAsync(
        string name, CustomerSegmentCriteria criteria, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Tên segment không được trống", nameof(name));
        ArgumentNullException.ThrowIfNull(criteria);

        var trimmed = name.Trim();
        if (trimmed.Length > MaxSegmentNameLength)
            throw new ArgumentOutOfRangeException(nameof(name), $"Tên segment tối đa {MaxSegmentNameLength} ký tự");

        var id = Guid.NewGuid();
        var key = SegmentKeyPrefix + id.ToString("D"); // 12 + 36 = 48 < Key cap 100
        var json = JsonSerializer.Serialize(new SegmentPayload(trimmed, criteria), JsonOptions);
        if (json.Length > MaxSegmentPayloadLength)
            throw new InvalidOperationException(
                $"Segment vượt giới hạn {MaxSegmentPayloadLength} ký tự của SystemSetting.Value — rút ngắn tên hoặc bớt filter.");

        db.SystemSettings.Add(new SystemSetting(CurrentSegmentTenant(), key, json));
        await db.SaveChangesAsync(ct);
        return new SavedSegment(id, trimmed, criteria);
    }

    public async Task<bool> DeleteSegmentAsync(Guid id, CancellationToken ct = default)
    {
        var tid = CurrentSegmentTenant();
        var key = SegmentKeyPrefix + id.ToString("D");
        var row = await db.SystemSettings
            .FirstOrDefaultAsync(s => !s.IsDeleted && s.TenantId == tid && s.Key == key, ct);
        if (row is null)
            return false;

        db.SystemSettings.Remove(row);
        await db.SaveChangesAsync(ct);
        return true;
    }

    // === Internals ===

    /// <summary>
    /// Tenant scope của segment + customer filter: tenant hiện tại khi resolve được,
    /// fallback TenantId.Empty sentinel (per-tenant SQLite + ops-flag convention).
    /// </summary>
    private TenantId CurrentSegmentTenant() => tenantProvider.HasTenant
        ? new TenantId(tenantProvider.TenantId)
        : new TenantId(Guid.Empty);

    /// <summary>
    /// Predicate chung cho count + GetCustomersByTagAsync → chip count luôn khớp list.
    /// null = key lạ. Base filter: !IsDeleted &amp;&amp; IsActive (giống GetBySegmentAsync).
    /// </summary>
    private IQueryable<Customer>? BuildTagQuery(string tagKey, DateTime utcNow)
    {
        var q = db.Customers.Where(c => !c.IsDeleted && c.IsActive);
        if (tenantProvider.HasTenant)
        {
            var tid = new TenantId(tenantProvider.TenantId);
            q = q.Where(c => c.TenantId == tid);
        }

        var d30 = utcNow.AddDays(-30);
        var d90 = utcNow.AddDays(-90);
        var month = utcNow.Month;

        return tagKey switch
        {
            TagNew => q.Where(c => c.CreatedAt >= d30),
            TagVip => q.Where(c => c.CustomerTier == "Gold" || c.CustomerTier == "Platinum"),
            TagLoyal => q.Where(c => c.TotalSpent >= LoyalTotalSpentThreshold),
            TagAtRisk => q.Where(c => c.LastOrderDate != null
                && c.LastOrderDate >= d90
                && c.LastOrderDate <= d30),
            TagDormant => q.Where(c => c.LastOrderDate != null && c.LastOrderDate < d90),
            // EF-translatable: Birthday.Value.Month (SQLite → strftime('%m', ...))
            TagBirthday => q.Where(c => c.Birthday != null && c.Birthday.Value.Month == month),
            _ => null
        };
    }

    private static SegmentPayload? TryDeserialize(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<SegmentPayload>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>JSON envelope trong SystemSetting.Value.</summary>
    private sealed record SegmentPayload(string Name, CustomerSegmentCriteria Criteria);
}
