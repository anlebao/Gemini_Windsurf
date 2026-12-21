using System.Net.Http.Json;
using System.Text.Json;
using VanAn.CoreHub.Services.Priority;

namespace VanAn.Gateway.Services.Priority;

/// <summary>
/// PR4A: Gateway-side impl của IPriorityShopInternalClient — forward route resolve tới
/// ShopERP internal endpoint (session validate + routing decision) rồi parse → ConciergeRouteResult.
/// </summary>
public sealed class PriorityConciergeShopClient(IPrioritySessionGatewayService sessions) : IPriorityShopInternalClient
{
    private sealed class RouteWire
    {
        public bool Found { get; set; }
        public bool Active { get; set; }
        public bool OwnerMismatch { get; set; }
        public Guid? CustomerId { get; set; }
        public Guid? TargetStaffUserId { get; set; }
        public string? RouteReason { get; set; }
        public bool IsManagerEscalation { get; set; }
        public bool StaffEligible { get; set; }
    }

    public async Task<ConciergeRouteResult?> ResolveRouteAsync(
        Guid tenantId, Guid sessionId, Guid? customerId, Guid? staffUserId,
        int escalationLevel, CancellationToken ct)
    {
        var resp = await sessions.ForwardConciergeRouteAsync(
            tenantId, sessionId, customerId, staffUserId, escalationLevel, ct);
        if (!resp.IsSuccessStatusCode)
            return null; // ShopERP unreachable/4xx-5xx → fail closed (Unavailable)

        var wire = await resp.Content.ReadFromJsonAsync<RouteWire>(
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true }, ct);
        if (wire is null)
            return null;

        return new ConciergeRouteResult(
            Found: wire.Found && !wire.OwnerMismatch,
            Active: wire.Active,
            CustomerId: wire.CustomerId,
            TargetStaffUserId: wire.TargetStaffUserId,
            RouteReason: wire.RouteReason,
            IsManagerEscalation: wire.IsManagerEscalation,
            StaffEligible: wire.StaffEligible);
    }
}
