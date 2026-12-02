using Microsoft.EntityFrameworkCore;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.ShopERP.Infrastructure;

namespace VanAn.ShopERP.Modules.CustomerContext;

public interface IIncidentService
{
    Task<List<CustomerContextIncidentDto>> GetAsync(
        Guid tenantId, Guid? customerId, int months = 24, CancellationToken ct = default);

    Task<bool> RecordAsync(
        Guid tenantId, Guid? customerId, IncidentCategory category, IncidentSeverity severity,
        string description, Guid? orderId = null, CancellationToken ct = default);

    Task<bool> ResolveAsync(
        Guid tenantId, Guid incidentId, string note, Guid? staffId, CancellationToken ct = default);
}

/// <summary>
/// CC-W3 (SRS §7.6, D12): sự cố CHỈ NỘI BỘ. Không có bề mặt công khai cho khách.
/// </summary>
public class IncidentService(ShopERPDbContext db) : IIncidentService
{
    public async Task<List<CustomerContextIncidentDto>> GetAsync(
        Guid tenantId, Guid? customerId, int months = 24, CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty)
            return new List<CustomerContextIncidentDto>();

        var tenant = new TenantId(tenantId);
        var since = DateTime.UtcNow.AddMonths(-Math.Clamp(months, 1, 60));

        var rows = await db.CustomerIncidents
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(i => !i.IsDeleted && i.TenantId == tenant && i.OpenedAt >= since
                && (customerId == null || i.CustomerId == customerId))
            .OrderByDescending(i => i.OpenedAt)
            .Take(20)
            .ToListAsync(ct);

        return rows.Select(Map).ToList();
    }

    public async Task<bool> RecordAsync(
        Guid tenantId, Guid? customerId, IncidentCategory category, IncidentSeverity severity,
        string description, Guid? orderId = null, CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty || string.IsNullOrWhiteSpace(description))
            return false;

        db.CustomerIncidents.Add(new CustomerIncident(
            new TenantId(tenantId), category, severity, description, customerId, orderId));

        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> ResolveAsync(
        Guid tenantId, Guid incidentId, string note, Guid? staffId, CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty || incidentId == Guid.Empty)
            return false;

        var tenant = new TenantId(tenantId);
        var incident = await db.CustomerIncidents
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(i => !i.IsDeleted && i.TenantId == tenant && i.Id == incidentId, ct);

        if (incident is null)
            return false;

        incident.Resolve(note, staffId ?? Guid.Empty);
        await db.SaveChangesAsync(ct);
        return true;
    }

    internal static CustomerContextIncidentDto Map(CustomerIncident i) => new()
    {
        Id = i.Id,
        Category = i.Category.ToString(),
        Severity = i.Severity.ToString(),
        Description = i.Description,
        OpenedAt = i.OpenedAt,
        ResolvedAt = i.ResolvedAt,
        ReopenCount = i.ReopenCount
    };
}
