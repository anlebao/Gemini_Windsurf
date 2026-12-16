using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Hubs;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Priority;
using VanAn.ShopERP.Modules.Priority;
using Xunit;

namespace VanAn.ShopERP.Tests.Priority;

/// <summary>
/// PR2B (task_pr2b §6): realtime token + hub group join + ping payload — T4, T5, T6.
/// T4: token create/validate per tenant+staff; expired/wrong-tenant/altered fail.
/// T5: OrderHub.JoinPriorityTenantGroup joins only when token validates.
/// T6: PrioritySessionChanged ping JSON carries no PII keys.
/// </summary>
public class PriorityRealtimeTokenTests
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid TenantB = Guid.Parse("00000000-0000-0000-0000-0000000000b2");
    private static readonly Guid StaffU1 = Guid.Parse("33333333-3333-3333-3333-333333333301");

    private static PriorityRealtimeTokenService NewTokenService()
        => new(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider(),
               NullLogger<PriorityRealtimeTokenService>.Instance);

    // ── T4: token lifecycle ──────────────────────────────────────────────────

    [Fact(DisplayName = "T4: create/validate ok; wrong tenant, expired, altered token all fail")]
    public async Task T4_Token_Lifecycle()
    {
        var svc = NewTokenService();

        var token = svc.CreateToken(TenantA, StaffU1);
        Assert.Equal(StaffU1, svc.ValidateToken(token, TenantA));

        // Wrong tenant → deny.
        Assert.Null(svc.ValidateToken(token, TenantB));

        // Altered token → deny.
        var altered = token[..^2] + (token[^2] == 'A' ? "BA" : "AB");
        Assert.Null(svc.ValidateToken(altered, TenantA));

        // Garbage token → deny, no throw.
        Assert.Null(svc.ValidateToken("garbage", TenantA));
        Assert.Null(svc.ValidateToken("", TenantA));

        // Expired → deny (tiny lifetime, then let it lapse).
        var shortlived = svc.CreateToken(TenantA, StaffU1, TimeSpan.FromMilliseconds(10));
        await Task.Delay(80);
        Assert.Null(svc.ValidateToken(shortlived, TenantA));
    }

    // ── T5: hub group join gated by token ────────────────────────────────────

    [Fact(DisplayName = "T5: JoinPriorityTenantGroup joins only with a valid token for that tenant")]
    public async Task T5_Hub_Join_Gated()
    {
        var tokens = NewTokenService();
        var hub = new OrderHub(
            new Mock<IOrderService>().Object,
            NullLogger<OrderHub>.Instance,
            tokens);

        var groups = new Mock<IGroupManager>();
        var ctx = new Mock<HubCallerContext>();
        ctx.Setup(c => c.ConnectionId).Returns("conn-1");
        hub.Groups = groups.Object;
        hub.Context = ctx.Object;

        // Valid → joined to the tenant-scoped priority group.
        var token = tokens.CreateToken(TenantA, StaffU1);
        await hub.JoinPriorityTenantGroup(TenantA, token);
        groups.Verify(g => g.AddToGroupAsync(
            "conn-1", $"priority_tenant_{TenantA}", It.IsAny<CancellationToken>()), Times.Once);

        // Wrong-tenant token → no join.
        var wrongTenant = tokens.CreateToken(TenantB, StaffU1);
        await hub.JoinPriorityTenantGroup(TenantA, wrongTenant);
        groups.Verify(g => g.AddToGroupAsync(
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);

        // Garbage token → no join, no throw.
        await hub.JoinPriorityTenantGroup(TenantA, "garbage");
        groups.Verify(g => g.AddToGroupAsync(
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    // ── T6: ping payload PII-free ────────────────────────────────────────────

    [Fact(DisplayName = "T6: PrioritySessionChanged ping JSON has sessionId/tenantId/status/changedAtUtc and no PII keys")]
    public void T6_Ping_No_Pii()
    {
        var payload = new PrioritySessionChangedPayload(
            Guid.NewGuid(), TenantA, "Active", DateTime.UtcNow);
        var json = System.Text.Json.JsonSerializer.Serialize(payload);

        Assert.Contains("sessionId", json);
        Assert.Contains("tenantId", json);
        Assert.Contains("status", json);
        Assert.Contains("changedAtUtc", json);
        Assert.DoesNotContain("customerId", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("fullName", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("phone", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("preferences", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("displayName", json, StringComparison.OrdinalIgnoreCase);
    }
}
