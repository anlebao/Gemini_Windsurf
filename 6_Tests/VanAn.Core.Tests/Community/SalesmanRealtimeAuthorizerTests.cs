using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services.Adapters;
using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.Core.Tests.Community;

/// <summary>
/// Comms matrix card #2 (2026-12-29): SalesmanRealtimeAuthorizer unit tests —
/// referral-party allow, staff-tenant allow, spam-gate (referral without a
/// referred customer), default-deny for strangers/nonexistent referrals.
/// SQLite in-memory (kept open per test, same harness as RemittanceSlaJobTests).
/// </summary>
public class SalesmanRealtimeAuthorizerTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly VanAnDbContext _context;
    private readonly SalesmanRealtimeAuthorizer _authorizer;

    private static readonly Guid Tenant1Id = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid Tenant2Id = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly Guid SalesmanId = Guid.NewGuid();
    private static readonly Guid CustomerId = Guid.NewGuid();
    private static readonly Guid StrangerId = Guid.NewGuid();

    public SalesmanRealtimeAuthorizerTests()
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

        _authorizer = new SalesmanRealtimeAuthorizer(_context, NullLogger<SalesmanRealtimeAuthorizer>.Instance);
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    /// <summary>Referral đã gắn khách (AttachToOrder = khách đã mua qua link của salesman).</summary>
    private async Task<Guid> SeedAttachedReferralAsync(
        Guid tenantId, Guid salesmanId, Guid customerId, Guid? orderId = null)
    {
        var referral = new SalesReferral(new TenantId(tenantId), salesmanId, "ABC123", Guid.NewGuid(), "P001");
        referral.AttachToOrder(orderId ?? Guid.NewGuid(), customerId, 100_000m, 0.05m);
        _context.SalesReferrals.Add(referral);
        await _context.SaveChangesAsync();
        return referral.Id;
    }

    /// <summary>Referral chưa gắn khách — chưa có ai để nhắn (spam-gate).</summary>
    private async Task<Guid> SeedUnattachedReferralAsync(Guid tenantId, Guid salesmanId)
    {
        var referral = new SalesReferral(new TenantId(tenantId), salesmanId, "ABC123", Guid.NewGuid(), "P001");
        _context.SalesReferrals.Add(referral);
        await _context.SaveChangesAsync();
        return referral.Id;
    }

    // === Tests ===

    [Fact(DisplayName = "SM1: Salesman của referral → allow")]
    public async Task Salesman_OfReferral_Allowed()
    {
        var referralId = await SeedAttachedReferralAsync(Tenant1Id, SalesmanId, CustomerId);

        Assert.True(await _authorizer.CanAccessAsync(
            RealtimeSubjectType.Salesman, referralId, SalesmanId));
    }

    [Fact(DisplayName = "SM2: Khách được giới thiệu → allow")]
    public async Task ReferredCustomer_Allowed()
    {
        var referralId = await SeedAttachedReferralAsync(Tenant1Id, SalesmanId, CustomerId);

        Assert.True(await _authorizer.CanAccessAsync(
            RealtimeSubjectType.Salesman, referralId, CustomerId));
    }

    [Fact(DisplayName = "SM3: Salesman khác (không phải party) → deny")]
    public async Task OtherSalesman_Denied()
    {
        var referralId = await SeedAttachedReferralAsync(Tenant1Id, SalesmanId, CustomerId);

        Assert.False(await _authorizer.CanAccessAsync(
            RealtimeSubjectType.Salesman, referralId, StrangerId));
    }

    [Fact(DisplayName = "SM4: Staff cùng tenant với referral → allow")]
    public async Task Staff_TenantMatch_Allowed()
    {
        var referralId = await SeedAttachedReferralAsync(Tenant1Id, SalesmanId, CustomerId);

        Assert.True(await _authorizer.CanAccessAsync(
            RealtimeSubjectType.Salesman, referralId, StrangerId, tenantId: Tenant1Id));
    }

    [Fact(DisplayName = "SM5: Staff khác tenant → deny")]
    public async Task Staff_TenantMismatch_Denied()
    {
        var referralId = await SeedAttachedReferralAsync(Tenant1Id, SalesmanId, CustomerId);

        Assert.False(await _authorizer.CanAccessAsync(
            RealtimeSubjectType.Salesman, referralId, StrangerId, tenantId: Tenant2Id));
    }

    [Fact(DisplayName = "SM6: Referral không tồn tại → deny")]
    public async Task NonexistentReferral_Denied()
    {
        Assert.False(await _authorizer.CanAccessAsync(
            RealtimeSubjectType.Salesman, Guid.NewGuid(), SalesmanId));
    }

    [Fact(DisplayName = "SM7: Spam-gate — referral chưa gắn khách → salesman bị deny")]
    public async Task UnattachedReferral_SalesmanDenied()
    {
        var referralId = await SeedUnattachedReferralAsync(Tenant1Id, SalesmanId);

        Assert.False(await _authorizer.CanAccessAsync(
            RealtimeSubjectType.Salesman, referralId, SalesmanId));
    }

    [Fact(DisplayName = "SM8: Spam-gate — staff tenant vẫn xem được referral chưa gắn khách")]
    public async Task UnattachedReferral_StaffStillAllowed()
    {
        var referralId = await SeedUnattachedReferralAsync(Tenant1Id, SalesmanId);

        Assert.True(await _authorizer.CanAccessAsync(
            RealtimeSubjectType.Salesman, referralId, StrangerId, tenantId: Tenant1Id));
    }

    [Fact(DisplayName = "SM9: Empty ids → deny")]
    public async Task EmptyIds_Denied()
    {
        Assert.False(await _authorizer.CanAccessAsync(
            RealtimeSubjectType.Salesman, Guid.Empty, SalesmanId));
        Assert.False(await _authorizer.CanAccessAsync(
            RealtimeSubjectType.Salesman, Guid.NewGuid(), Guid.Empty));
    }
}
