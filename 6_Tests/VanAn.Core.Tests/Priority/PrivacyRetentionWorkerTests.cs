using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services.Privacy;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate;
using VanAn.Shared.Domain.Aggregates.SystemSettingAggregate;
using VanAn.Shared.Domain.Common;
using Xunit;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR1C — PrivacyDataRetentionWorker: purges DataAccessAudit past retention window only.
/// Dry-run default; destructive only when SystemSetting PrivacyRetentionWorker_Enabled="true";
/// retention window configurable via SystemSetting PrivacyAuditRetentionDays (default 730).
/// </summary>
public class PrivacyRetentionWorkerTests
{
    private static readonly Guid CustomerId = Guid.Parse("73000000-0000-0000-0000-0000000000a1");

    private static DataAccessAudit SeedAudit(TestContextScope scope, DateTime accessedAt)
    {
        var audit = DataAccessAudit.Record(new DataAccessAuditEntry(
            CustomerId,
            DataAccessActorType.Customer,
            ActorUserId: null,
            AccessorTenantId: null,
            DataAccessAction.ViewProfile,
            Purpose: null,
            DataCategory: null,
            FieldsAccessed: "basicProfile",
            Endpoint: "GET /api/v1/priority/privacy/access-history",
            DataAccessOutcome.Allowed,
            ReasonCode: null,
            CorrelationId: null), accessedAt);
        scope.Context.DataAccessAudits.Add(audit);
        return audit;
    }

    private static ServiceProvider BuildSp(TestContextScope scope, bool enabled, string? retentionDays = null)
    {
        if (enabled)
        {
            scope.Context.SystemSettings.Add(new SystemSetting(
                new TenantId(PlatformIds.PlatformTenant), "PrivacyRetentionWorker_Enabled", "true"));
        }
        if (retentionDays is not null)
        {
            scope.Context.SystemSettings.Add(new SystemSetting(
                new TenantId(PlatformIds.PlatformTenant), "PrivacyAuditRetentionDays", retentionDays));
        }
        scope.Context.SaveChanges();
        return new ServiceCollection()
            .AddSingleton<IVanAnDbContext>(scope.Context)
            .BuildServiceProvider();
    }

    [Fact(DisplayName = "PrivacyRetention dry-run default — counts but never deletes")]
    public async Task DryRun_Default_NoDeletion()
    {
        var scope = VanAnDbContextTestFactory.Create();
        using (scope)
        {
            var old = SeedAudit(scope, DateTime.UtcNow.AddDays(-800));
            scope.Context.SaveChanges();
            var sp = BuildSp(scope, enabled: false);

            var count = await PrivacyDataRetentionWorker.RunOnceAsync(sp, NullLogger.Instance, CancellationToken.None);

            count.Should().Be(0, "dry-run only logs — rows stay");
            var remaining = await scope.Context.DataAccessAudits.IgnoreQueryFilters().CountAsync();
            remaining.Should().Be(1);
        }
    }

    [Fact(DisplayName = "PrivacyRetention enabled — purges rows older than 730-day default, keeps fresh rows")]
    public async Task Enabled_PurgesExpiredOnly()
    {
        var scope = VanAnDbContextTestFactory.Create();
        using (scope)
        {
            var old = SeedAudit(scope, DateTime.UtcNow.AddDays(-800));
            var fresh = SeedAudit(scope, DateTime.UtcNow.AddDays(-10));
            scope.Context.SaveChanges();
            var sp = BuildSp(scope, enabled: true);

            var count = await PrivacyDataRetentionWorker.RunOnceAsync(sp, NullLogger.Instance, CancellationToken.None);

            count.Should().Be(1);
            var remaining = await scope.Context.DataAccessAudits.IgnoreQueryFilters().ToListAsync();
            remaining.Should().ContainSingle();
            remaining[0].Id.Should().Be(fresh.Id);
        }
    }

    [Fact(DisplayName = "PrivacyRetention honors PrivacyAuditRetentionDays override")]
    public async Task Enabled_HonorsRetentionDaysSetting()
    {
        var scope = VanAnDbContextTestFactory.Create();
        using (scope)
        {
            var midAge = SeedAudit(scope, DateTime.UtcNow.AddDays(-40));
            scope.Context.SaveChanges();
            var sp = BuildSp(scope, enabled: true, retentionDays: "30");

            var count = await PrivacyDataRetentionWorker.RunOnceAsync(sp, NullLogger.Instance, CancellationToken.None);

            count.Should().Be(1, "30-day override purges the 40-day-old row");
            (await scope.Context.DataAccessAudits.IgnoreQueryFilters().CountAsync()).Should().Be(0);
        }
    }

    [Fact(DisplayName = "PrivacyRetention never touches PrivacyRequest rows")]
    public async Task Enabled_NeverPurgesPrivacyRequests()
    {
        var scope = VanAnDbContextTestFactory.Create();
        using (scope)
        {
            var request = PrivacyRequest.Create(
                CustomerId, PrivacyRequestType.Erasure, null, null, null,
                DateTime.UtcNow.AddDays(-2000));
            scope.Context.PrivacyRequests.Add(request);
            scope.Context.SaveChanges();
            var sp = BuildSp(scope, enabled: true);

            await PrivacyDataRetentionWorker.RunOnceAsync(sp, NullLogger.Instance, CancellationToken.None);

            var requests = await scope.Context.PrivacyRequests.IgnoreQueryFilters().ToListAsync();
            requests.Should().HaveCount(1, "PrivacyRequest is legal evidence — never purged by this worker");
        }
    }
}
