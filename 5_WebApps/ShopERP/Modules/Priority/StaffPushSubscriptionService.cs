using Microsoft.EntityFrameworkCore;
using VanAn.ShopERP.Infrastructure;
using VanAn.Shared.Domain;

namespace VanAn.ShopERP.Modules.Priority;

/// <summary>
/// PR2B (task card §4.2): upsert/deactivate staff push subscriptions.
/// Idempotent theo (TenantId,StaffUserId,EndpointHash) — resubscribe cùng endpoint
/// = renew row cũ, không duplicate. Unique-index race → reload + update.
/// </summary>
public interface IStaffPushSubscriptionService
{
    Task<StaffPushSubscription> SubscribeAsync(
        Guid tenantId, Guid staffUserId, string subscriptionJson, string? userAgent, CancellationToken ct);
    /// <summary>Soft-deactivate (tenant,staff,endpoint|all-when-null). Trả số row đổi.</summary>
    Task<int> UnsubscribeAsync(Guid tenantId, Guid staffUserId, string? endpoint, CancellationToken ct);
}

public sealed class StaffPushSubscriptionService(ShopERPDbContext db) : IStaffPushSubscriptionService
{
    public async Task<StaffPushSubscription> SubscribeAsync(
        Guid tenantId, Guid staffUserId, string subscriptionJson, string? userAgent, CancellationToken ct)
    {
        // Create validates + extracts endpoint hash (throws on malformed JSON/keys).
        var incoming = StaffPushSubscription.Create(
            new TenantId(tenantId), staffUserId, subscriptionJson, userAgent);

        var existing = await db.StaffPushSubscriptions
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.TenantId == incoming.TenantId
                && s.StaffUserId == staffUserId
                && s.EndpointHash == incoming.EndpointHash, ct);
        if (existing is not null)
        {
            existing.UpdateSubscription(subscriptionJson, userAgent); // renew, idempotent
            await db.SaveChangesAsync(ct);
            return existing;
        }

        db.StaffPushSubscriptions.Add(incoming);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Unique-index race (T3): ai đó insert trước → đọc row thắng + update.
            db.ChangeTracker.Clear();
            var winner = await db.StaffPushSubscriptions
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(s => s.TenantId == incoming.TenantId
                    && s.StaffUserId == staffUserId
                    && s.EndpointHash == incoming.EndpointHash, ct);
            if (winner is null)
                throw;
            winner.UpdateSubscription(subscriptionJson, userAgent);
            await db.SaveChangesAsync(ct);
            return winner;
        }
        return incoming;
    }

    public async Task<int> UnsubscribeAsync(
        Guid tenantId, Guid staffUserId, string? endpoint, CancellationToken ct)
    {
        var tenant = new TenantId(tenantId);
        var query = db.StaffPushSubscriptions
            .IgnoreQueryFilters()
            .Where(s => s.TenantId == tenant && s.StaffUserId == staffUserId && s.IsActive);
        if (!string.IsNullOrWhiteSpace(endpoint))
        {
            var hash = StaffPushSubscription.ComputeEndpointHash(endpoint.Trim());
            query = query.Where(s => s.EndpointHash == hash);
        }

        var subs = await query.ToListAsync(ct);
        foreach (var s in subs)
            s.MarkAsInactive();
        if (subs.Count > 0)
            await db.SaveChangesAsync(ct);
        return subs.Count;
    }
}
