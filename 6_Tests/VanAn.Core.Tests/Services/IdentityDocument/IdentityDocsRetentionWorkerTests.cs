using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.IdentityDocument;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.IdentityDocumentAggregate;
using VanAn.Shared.Domain.Aggregates.SystemSettingAggregate;
using VanAn.Shared.Domain.Common;
using Xunit;

namespace VanAn.Core.Tests.Services.IdentityDocument;

/// <summary>
/// DV-1 Phase 3 (NĐ13/2023): retention worker — purge Rejected/Superseded/deleted
/// vault docs +31d. DRY-RUN mặc định; destructive khi SystemSetting
/// IdentityDocs.Retention.Enabled == "true".
/// </summary>
public class IdentityDocsRetentionWorkerTests
{
    private static readonly Guid CustomerId = Guid.NewGuid();
    private readonly Mock<IR2StorageService> _r2Mock = new();

    private CustomerIdentityDocument SeedDoc(
        TestContextScope scope, string r2Key, IdentityDocumentStatus status, bool deleted = false)
    {
        var doc = CustomerIdentityDocument.Create(CustomerId, IdentityDocumentType.IdCardFront,
            r2Key, $"h-{r2Key}", "membership");
        if (status == IdentityDocumentStatus.Rejected) doc.MarkRejected(Guid.NewGuid(), "x");
        if (status == IdentityDocumentStatus.Superseded) doc.MarkSuperseded();
        if (status == IdentityDocumentStatus.Verified) doc.MarkVerified(Guid.NewGuid());
        if (deleted) doc.SoftDelete();
        // Age the row past retention cutoff.
        typeof(CustomerIdentityDocument).GetProperty(nameof(BaseEntity.UpdatedAt))!
            .SetValue(doc, DateTime.UtcNow.AddDays(-40));
        scope.Context.CustomerIdentityDocuments.Add(doc);
        return doc;
    }

    private ServiceProvider BuildSp(TestContextScope scope, bool enabled)
    {
        if (enabled)
        {
            scope.Context.SystemSettings.Add(new SystemSetting(
                new TenantId(PlatformIds.PlatformTenant), "IdentityDocs.Retention.Enabled", "true"));
            scope.Context.SaveChanges();
        }
        return new ServiceCollection()
            .AddSingleton<IVanAnDbContext>(scope.Context)
            .AddSingleton(_r2Mock.Object)
            .BuildServiceProvider();
    }

    [Fact(DisplayName = "Retention_DryRunDefault_NoDeletion")]
    public async Task DryRun()
    {
        var scope = VanAnDbContextTestFactory.Create();
        using (scope)
        {
            var doc = SeedDoc(scope, "identity-docs/old.enc", IdentityDocumentStatus.Rejected);
            scope.Context.SaveChanges();
            _r2Mock.Setup(r => r.DeleteObjectsAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(1);
            var sp = BuildSp(scope, enabled: false);

            await IdentityDocsRetentionWorker.RunOnceAsync(sp, NullLogger.Instance, CancellationToken.None);

            _r2Mock.Verify(r => r.DeleteObjectsAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()),
                Times.Never); // dry-run — chỉ log
        }
    }

    [Fact(DisplayName = "Retention_Enabled_PurgesRejectedSupersededDeleted")]
    public async Task Enabled_Purges()
    {
        var scope = VanAnDbContextTestFactory.Create();
        using (scope)
        {
            var rejected = SeedDoc(scope, "identity-docs/rej.enc", IdentityDocumentStatus.Rejected);
            var superseded = SeedDoc(scope, "identity-docs/sup.enc", IdentityDocumentStatus.Superseded);
            var deleted = SeedDoc(scope, "identity-docs/del.enc", IdentityDocumentStatus.Pending, deleted: true);
            var pending = SeedDoc(scope, "identity-docs/keep.jpg", IdentityDocumentStatus.Pending);
            var verified = SeedDoc(scope, "identity-docs/keep2.jpg", IdentityDocumentStatus.Verified);
            var young = SeedDoc(scope, "identity-docs/young.enc", IdentityDocumentStatus.Rejected);
            typeof(CustomerIdentityDocument).GetProperty(nameof(BaseEntity.UpdatedAt))!
                .SetValue(young, DateTime.UtcNow); // chưa quá hạn — giữ
            scope.Context.SaveChanges();

            var purgedKeys = new List<string>();
            _r2Mock.Setup(r => r.DeleteObjectsAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
                .Callback<IEnumerable<string>, CancellationToken>((keys, _) => purgedKeys.AddRange(keys))
                .ReturnsAsync(3);
            var sp = BuildSp(scope, enabled: true);

            var count = await IdentityDocsRetentionWorker.RunOnceAsync(sp, NullLogger.Instance, CancellationToken.None);

            count.Should().Be(3);
            purgedKeys.Should().BeEquivalentTo(new[]
            {
                rejected.R2Key, superseded.R2Key, deleted.R2Key
            });
            // Pending/Verified/young — không bị đụng
            purgedKeys.Should().NotContain(pending.R2Key);
            purgedKeys.Should().NotContain(verified.R2Key);
            purgedKeys.Should().NotContain(young.R2Key);
        }
    }
}
