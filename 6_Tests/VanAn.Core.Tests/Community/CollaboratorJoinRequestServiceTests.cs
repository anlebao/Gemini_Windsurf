using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Community;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.CommunityAggregate;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using Xunit;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Core.Tests.Community;

/// <summary>
/// CE-2.5: CollaboratorJoinRequestService unit tests.
/// Tests: submit (→Submitted), duplicate guard, tenant IDOR guard, my-requests scoping,
/// owner-only pending/approve/reject (Tenant.OwnerCustomerId), status transitions persisted.
/// Uses SQLite in-memory + Mock ICommunityAdminService (same pattern as
/// CollaboratorVerificationServiceTests).
/// </summary>
public class CollaboratorJoinRequestServiceTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly VanAnDbContext _context;
    private readonly Mock<ICommunityAdminService> _adminMock;
    private readonly CollaboratorJoinRequestService _service;
    private static readonly Guid TenantId = Guid.Parse("00000000-0000-0000-0000-0000000000b1");
    private static readonly Guid OtherTenantId = Guid.Parse("00000000-0000-0000-0000-0000000000b2");

    public CollaboratorJoinRequestServiceTests()
    {
        _connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared");
        _connection.Open();

        var efServiceProvider = new ServiceCollection().AddEntityFrameworkSqlite().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<VanAnDbContext>()
            .UseInternalServiceProvider(efServiceProvider).UseSqlite(_connection)
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        _context = new VanAnDbContext(options);
        _context.Database.EnsureCreated();

        _adminMock = new Mock<ICommunityAdminService>();
        _adminMock
            .Setup(a => a.ActivateRoleForTenantAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CommunityRoleType>(),
                It.IsAny<Guid>(), It.IsAny<bool>()))
            .ReturnsAsync((Guid tid, Guid cid, CommunityRoleType role, Guid by, bool _) =>
                new CommunityRole(new TenantId(tid), cid, role, by));

        _service = new CollaboratorJoinRequestService(
            _context, _adminMock.Object, NullLogger<CollaboratorJoinRequestService>.Instance);
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    // === Seed helpers ===

    private async Task SeedTenantAsync(Guid tenantId, Guid? ownerCustomerId = null)
    {
        var tenant = Tenant.CreateCompany(new TenantId(tenantId), $"Shop {tenantId:N}",
            TenantSettings.Empty().WithCoordinates(10.8, 106.7));
        if (ownerCustomerId.HasValue)
            tenant.AssignOwnerCustomer(ownerCustomerId.Value);
        _context.Tenants.Add(tenant);
        await _context.SaveChangesAsync();
    }

    /// <summary>Seed tenant + owner customer; returns owner customer Id.</summary>
    private async Task<Guid> SeedOwnedTenantAsync(Guid tenantId)
    {
        var tenant = Tenant.CreateCompany(new TenantId(tenantId), $"Shop {tenantId:N}",
            TenantSettings.Empty().WithCoordinates(10.8, 106.7));
        _context.Tenants.Add(tenant);
        var owner = new Customer(new TenantId(tenantId), "Owner", "0909999999");
        _context.Customers.Add(owner);
        tenant.AssignOwnerCustomer(owner.Id);
        await _context.SaveChangesAsync();
        return owner.Id;
    }

    private async Task<Guid> SeedCustomerAsync(Guid tenantId, string name = "Test Customer")
    {
        var customer = new Customer(new TenantId(tenantId), name, "0901234567");
        _context.Customers.Add(customer);
        await _context.SaveChangesAsync();
        return customer.Id;
    }

    private async Task<CollaboratorJoinRequestDto> SubmitForCustomerAsync(
        Guid customerId, Guid tenantId, CommunityRoleType role = CommunityRoleType.Shipper)
    {
        return await _service.SubmitAsync(customerId, tenantId, role, "note");
    }

    // === SubmitAsync ===

    [Fact]
    public async Task SubmitAsync_CreatesSubmittedRequest()
    {
        await SeedTenantAsync(TenantId);
        var customerId = await SeedCustomerAsync(TenantId);

        var dto = await _service.SubmitAsync(customerId, TenantId, CommunityRoleType.Shipper, "hello");

        Assert.Equal("Submitted", dto.Status);
        Assert.NotNull(dto.SubmittedAt);
        var persisted = await _context.CollaboratorJoinRequests.SingleAsync(r => r.Id == dto.Id);
        Assert.Equal(CollaboratorJoinRequestStatus.Submitted, persisted.Status);
        Assert.Equal(customerId, persisted.CustomerId);
    }

    [Fact]
    public async Task SubmitAsync_DuplicateActiveRequest_Throws()
    {
        await SeedTenantAsync(TenantId);
        var customerId = await SeedCustomerAsync(TenantId);
        await SubmitForCustomerAsync(customerId, TenantId);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.SubmitAsync(customerId, TenantId, CommunityRoleType.Shipper, null));
    }

    [Fact]
    public async Task SubmitAsync_DifferentRole_Allowed()
    {
        await SeedTenantAsync(TenantId);
        var customerId = await SeedCustomerAsync(TenantId);
        await SubmitForCustomerAsync(customerId, TenantId, CommunityRoleType.Shipper);

        var dto = await _service.SubmitAsync(customerId, TenantId, CommunityRoleType.Salesman, null);
        Assert.Equal("Submitted", dto.Status);
    }

    [Fact]
    public async Task SubmitAsync_WrongTenant_ThrowsIdor()
    {
        await SeedTenantAsync(TenantId);
        await SeedTenantAsync(OtherTenantId);
        var customerId = await SeedCustomerAsync(TenantId);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _service.SubmitAsync(customerId, OtherTenantId, CommunityRoleType.Shipper, null));
    }

    [Fact]
    public async Task SubmitAsync_UnknownCustomer_Throws()
    {
        await SeedTenantAsync(TenantId);
        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            _service.SubmitAsync(Guid.NewGuid(), TenantId, CommunityRoleType.Shipper, null));
    }

    [Fact]
    public async Task SubmitAsync_InactiveTenant_Throws()
    {
        await SeedTenantAsync(TenantId);
        var customerId = await SeedCustomerAsync(TenantId);
        // Tenant đích không tồn tại → KeyNotFoundException
        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            _service.SubmitAsync(customerId, OtherTenantId, CommunityRoleType.Shipper, null));
    }

    // === MyAsync ===

    [Fact]
    public async Task MyAsync_ReturnsOnlyOwnRequests()
    {
        await SeedTenantAsync(TenantId);
        var alice = await SeedCustomerAsync(TenantId, "Alice");
        var bob = await SeedCustomerAsync(TenantId, "Bob");
        await SubmitForCustomerAsync(alice, TenantId);
        await SubmitForCustomerAsync(bob, TenantId, CommunityRoleType.Salesman);

        var mine = await _service.MyAsync(alice);

        Assert.Single(mine.Items);
        Assert.Equal(alice, mine.Items[0].CustomerId);
    }

    // === PendingForTenantAsync (owner guard) ===

    [Fact]
    public async Task PendingForTenantAsync_Owner_SeesRequests()
    {
        var ownerId = await SeedOwnedTenantAsync(TenantId);
        var customerId = await SeedCustomerAsync(TenantId);
        await SubmitForCustomerAsync(customerId, TenantId);

        var result = await _service.PendingForTenantAsync(TenantId, ownerId);

        Assert.Single(result.Items);
        Assert.Equal(customerId, result.Items[0].CustomerId);
    }

    [Fact]
    public async Task PendingForTenantAsync_NonOwner_Throws()
    {
        var ownerId = await SeedOwnedTenantAsync(TenantId);
        var stranger = await SeedCustomerAsync(TenantId, "Stranger");

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _service.PendingForTenantAsync(TenantId, stranger));
    }

    // === ApproveAsync ===

    [Fact]
    public async Task ApproveAsync_Owner_ApprovesAndActivatesRole()
    {
        var ownerId = await SeedOwnedTenantAsync(TenantId);
        var customerId = await SeedCustomerAsync(TenantId);
        var dto = await SubmitForCustomerAsync(customerId, TenantId);

        var result = await _service.ApproveAsync(dto.Id, ownerId);

        Assert.Equal("Approved", result.Status);
        _adminMock.Verify(a => a.ActivateRoleForTenantAsync(
            TenantId, customerId, CommunityRoleType.Shipper, ownerId, false), Times.Once);

        var persisted = await _context.CollaboratorJoinRequests
            .AsNoTracking().SingleAsync(r => r.Id == dto.Id);
        Assert.Equal(CollaboratorJoinRequestStatus.Approved, persisted.Status);
        Assert.Equal(ownerId, persisted.ReviewedByUserId);
        Assert.NotNull(persisted.ReviewedAt);
    }

    [Fact]
    public async Task ApproveAsync_NonOwner_Throws()
    {
        var ownerId = await SeedOwnedTenantAsync(TenantId);
        var customerId = await SeedCustomerAsync(TenantId);
        var dto = await SubmitForCustomerAsync(customerId, TenantId);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _service.ApproveAsync(dto.Id, customerId));

        _adminMock.Verify(a => a.ActivateRoleForTenantAsync(
            It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CommunityRoleType>(),
            It.IsAny<Guid>(), It.IsAny<bool>()), Times.Never);
    }

    [Fact]
    public async Task ApproveAsync_AlreadyApproved_Throws()
    {
        var ownerId = await SeedOwnedTenantAsync(TenantId);
        var customerId = await SeedCustomerAsync(TenantId);
        var dto = await SubmitForCustomerAsync(customerId, TenantId);
        await _service.ApproveAsync(dto.Id, ownerId);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.ApproveAsync(dto.Id, ownerId));
    }

    [Fact]
    public async Task ApproveAsync_NotFound_Throws()
    {
        var ownerId = await SeedOwnedTenantAsync(TenantId);

        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            _service.ApproveAsync(Guid.NewGuid(), ownerId));
    }

    // === RejectAsync ===

    [Fact]
    public async Task RejectAsync_Owner_PersistsRejectedWithReason()
    {
        var ownerId = await SeedOwnedTenantAsync(TenantId);
        var customerId = await SeedCustomerAsync(TenantId);
        var dto = await SubmitForCustomerAsync(customerId, TenantId);

        var result = await _service.RejectAsync(dto.Id, ownerId, "Không phù hợp");

        Assert.Equal("Rejected", result.Status);
        var persisted = await _context.CollaboratorJoinRequests
            .AsNoTracking().SingleAsync(r => r.Id == dto.Id);
        Assert.Equal(CollaboratorJoinRequestStatus.Rejected, persisted.Status);
        Assert.Equal("Không phù hợp", persisted.RejectionReason);
    }

    [Fact]
    public async Task RejectAsync_EmptyReason_Throws()
    {
        var ownerId = await SeedOwnedTenantAsync(TenantId);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            _service.RejectAsync(Guid.NewGuid(), ownerId, "   "));
    }

    [Fact]
    public async Task RejectAsync_NonOwner_Throws()
    {
        var ownerId = await SeedOwnedTenantAsync(TenantId);
        var customerId = await SeedCustomerAsync(TenantId);
        var dto = await SubmitForCustomerAsync(customerId, TenantId);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _service.RejectAsync(dto.Id, customerId, "no"));
    }

    [Fact]
    public async Task RejectedRequest_CanResubmit()
    {
        var ownerId = await SeedOwnedTenantAsync(TenantId);
        var customerId = await SeedCustomerAsync(TenantId);
        var dto = await SubmitForCustomerAsync(customerId, TenantId);
        await _service.RejectAsync(dto.Id, ownerId, "no");

        var resubmitted = await _service.SubmitAsync(customerId, TenantId, CommunityRoleType.Shipper, "retry");
        Assert.Equal("Submitted", resubmitted.Status);
        Assert.NotEqual(dto.Id, resubmitted.Id);
    }
}
