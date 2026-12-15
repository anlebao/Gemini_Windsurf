using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Priority;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using VanAn.Shared.Domain.Common;
using Xunit;
using TenantEntity = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR1A TDD — SharingGrant domain/service/outbox tests (T3, T8, T9, T22).
/// </summary>
public class SharingGrantServiceTests
{
    private static readonly Guid CustomerId = Guid.Parse("30000000-0000-0000-0000-0000000000c1");
    private static readonly Guid TenantId = Guid.Parse("40000000-0000-0000-0000-0000000000a1");
    private static readonly Guid OtherTenantId = Guid.Parse("40000000-0000-0000-0000-0000000000b2");

    private static (TestContextScope Scope, SharingGrantService Service) CreateService(bool seedTenant = true)
    {
        var scope = VanAnDbContextTestFactory.Create();
        if (seedTenant)
        {
            scope.Context.Tenants.Add(TenantEntity.CreateCompany(new TenantId(TenantId), "Priority Tenant A"));
            scope.Context.Tenants.Add(TenantEntity.CreateCompany(new TenantId(OtherTenantId), "Priority Tenant B"));
            scope.Context.SaveChanges();
            scope.Context.ChangeTracker.Clear();
        }

        var service = new SharingGrantService(
            scope.Context,
            new OutboxRepository(scope.Context),
            NullLogger<SharingGrantService>.Instance);
        return (scope, service);
    }

    private static CreateSharingGrantCommand Command(
        Guid? tenantId = null,
        SharingDataCategory category = SharingDataCategory.BasicProfile,
        DateTime? expiresAt = null,
        string? idempotencyKey = null)
        => new(CustomerId, tenantId ?? TenantId, category, expiresAt, ConsentSource.Api, idempotencyKey);

    [Fact(DisplayName = "T3: SharingGrant factory syncs identity and IsCurrentlyValid only while active/unexpired")]
    public void T3_SharingGrantFactory_SyncsIdentityAndValidity()
    {
        var future = DateTime.UtcNow.AddHours(1);
        var grant = SharingGrant.Create(CustomerId, TenantId, SharingDataCategory.BasicProfile, future, ConsentSource.Api, "sg-1");

        grant.Id.Should().Be(grant.SharingGrantId.Value);
        grant.TenantId.Value.Should().Be(PlatformIds.PlatformTenant);
        grant.GrantedAt.Kind.Should().Be(DateTimeKind.Utc);
        grant.ExpiresAt!.Value.Kind.Should().Be(DateTimeKind.Utc);
        grant.IsCurrentlyValid(DateTime.UtcNow).Should().BeTrue();
        grant.IsCurrentlyValid(future.AddTicks(1)).Should().BeFalse();

        grant.Revoke(DateTime.UtcNow);
        grant.IsCurrentlyValid(DateTime.UtcNow).Should().BeFalse();
    }

    [Fact(DisplayName = "T8: ExpiresAt in the past is rejected when creating SharingGrant")]
    public async Task T8_PastExpiresAt_Rejected()
    {
        var domainAct = () => SharingGrant.Create(
            CustomerId, TenantId, SharingDataCategory.BasicProfile,
            DateTime.UtcNow.AddMinutes(-1), ConsentSource.Api, null);
        domainAct.Should().Throw<ArgumentException>();

        var (scope, sut) = CreateService();
        using (scope)
        {
            var act = () => sut.CreateOrReactivateAsync(
                Command(expiresAt: DateTime.UtcNow.AddMinutes(-1)), CancellationToken.None);
            await act.Should().ThrowAsync<ArgumentException>();
        }
    }

    [Fact(DisplayName = "T9: revoking a SharingGrant twice is idempotent and keeps first RevokedAt")]
    public async Task T9_RevokeTwice_Idempotent()
    {
        var (scope, sut) = CreateService();
        using (scope)
        {
            var created = await sut.CreateOrReactivateAsync(Command(), CancellationToken.None);
            var first = await sut.RevokeAsync(created.GrantId, CustomerId, CancellationToken.None);
            var second = await sut.RevokeAsync(created.GrantId, CustomerId, CancellationToken.None);

            second.GrantId.Should().Be(first.GrantId);
            second.Status.Should().Be(SharingGrantStatus.Revoked);
            second.RevokedAt.Should().Be(first.RevokedAt);
            (await scope.Context.SharingGrants.IgnoreQueryFilters().CountAsync()).Should().Be(1);
        }
    }

    [Fact(DisplayName = "T9b: revoked grant can be reactivated on same row without violating unique tuple")]
    public async Task T9b_RevokedGrant_ReactivatesSameRow()
    {
        var (scope, sut) = CreateService();
        using (scope)
        {
            var created = await sut.CreateOrReactivateAsync(Command(idempotencyKey: "sg-create"), CancellationToken.None);
            await sut.RevokeAsync(created.GrantId, CustomerId, CancellationToken.None);

            var reactivated = await sut.CreateOrReactivateAsync(Command(idempotencyKey: "sg-reactivate"), CancellationToken.None);

            reactivated.GrantId.Should().Be(created.GrantId);
            reactivated.Status.Should().Be(SharingGrantStatus.Active);
            (await scope.Context.SharingGrants.IgnoreQueryFilters().CountAsync()).Should().Be(1);
        }
    }

    [Fact(DisplayName = "T22: sharing create/revoke enqueue events and event types camel-split to expected NATS subjects")]
    public async Task T22_SharingOutboxEvents_AndSubjectNames()
    {
        var (scope, sut) = CreateService();
        using (scope)
        {
            var expiresAt = DateTime.UtcNow.AddHours(2);
            var created = await sut.CreateOrReactivateAsync(Command(expiresAt: expiresAt), CancellationToken.None);
            await sut.RevokeAsync(created.GrantId, CustomerId, CancellationToken.None);

            var events = await scope.Context.OutboxMessages.IgnoreQueryFilters()
                .Where(m => m.EventType == EventTypes.SharingGrantCreated || m.EventType == EventTypes.SharingGrantRevoked)
                .OrderBy(m => m.CreatedAt)
                .ToListAsync();

            events.Should().HaveCount(2);
            events[0].EventType.Should().Be(EventTypes.SharingGrantCreated);
            events[1].EventType.Should().Be(EventTypes.SharingGrantRevoked);

            using var createdJson = JsonDocument.Parse(events[0].EventData);
            createdJson.RootElement.GetProperty("grantId").GetGuid().Should().Be(created.GrantId);
            createdJson.RootElement.GetProperty("customerId").GetGuid().Should().Be(CustomerId);
            createdJson.RootElement.GetProperty("tenantId").GetGuid().Should().Be(TenantId);
            createdJson.RootElement.GetProperty("dataCategory").GetString().Should().Be(nameof(SharingDataCategory.BasicProfile));

            var buildSubject = typeof(NatsSyncWorker).GetMethod("BuildSubject", BindingFlags.NonPublic | BindingFlags.Static);
            buildSubject.Should().NotBeNull();
            string Subject(string eventType) => (string)buildSubject!.Invoke(null, new object?[] { eventType, "cloud", null })!;
            Subject(EventTypes.ConsentGranted).Should().Be("vanan.cloud.consent.granted");
            Subject(EventTypes.ConsentRevoked).Should().Be("vanan.cloud.consent.revoked");
            Subject(EventTypes.SharingGrantCreated).Should().Be("vanan.cloud.sharing.grant.created");
            Subject(EventTypes.SharingGrantRevoked).Should().Be("vanan.cloud.sharing.grant.revoked");
        }
    }

    [Fact(DisplayName = "Sharing service rejects grants for unknown tenant")]
    public async Task Create_UnknownTenant_Rejected()
    {
        var (scope, sut) = CreateService(seedTenant: false);
        using (scope)
        {
            var act = () => sut.CreateOrReactivateAsync(Command(), CancellationToken.None);
            await act.Should().ThrowAsync<KeyNotFoundException>();
        }
    }

    [Fact(DisplayName = "HasValidGrant only true for matching customer/tenant/category while active")]
    public async Task HasValidGrant_ScopedCorrectly()
    {
        var (scope, sut) = CreateService();
        using (scope)
        {
            await sut.CreateOrReactivateAsync(Command(), CancellationToken.None);

            (await sut.HasValidGrantAsync(CustomerId, TenantId, SharingDataCategory.BasicProfile, CancellationToken.None)).Should().BeTrue();
            (await sut.HasValidGrantAsync(CustomerId, OtherTenantId, SharingDataCategory.BasicProfile, CancellationToken.None)).Should().BeFalse();
            (await sut.HasValidGrantAsync(CustomerId, TenantId, SharingDataCategory.ContactInfo, CancellationToken.None)).Should().BeFalse();
            (await sut.HasValidGrantAsync(Guid.NewGuid(), TenantId, SharingDataCategory.BasicProfile, CancellationToken.None)).Should().BeFalse();
        }
    }
}
