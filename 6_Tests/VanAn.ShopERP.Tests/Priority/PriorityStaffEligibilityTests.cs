using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Modules.Priority;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using DemoUser = VanAn.Shared.Domain.Aggregates.UserAggregate.DemoUser;
using UserRole = VanAn.Shared.Domain.Aggregates.UserAggregate.UserRole;
using Xunit;

namespace VanAn.ShopERP.Tests.Priority;

/// <summary>
/// PR2B (task_pr2b §6): staff eligibility for notification fan-out — T7, T8.
/// Eligible = active Shift (EndTime==null) + DemoUser IsActive + Role in {Staff, Owner}.
/// T7: ended shift / inactive user / Guard / Masterchef / StoreKeeper all excluded.
/// T8: tenant B staff+shifts never selected for tenant A.
/// </summary>
public class PriorityStaffEligibilityTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid TenantB = Guid.Parse("00000000-0000-0000-0000-0000000000b2");

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;

    public PriorityStaffEligibilityTests()
    {
        _connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared;Foreign Keys=False");
        _connection.Open();
        var ef = new ServiceCollection().AddEntityFrameworkSqlite().BuildServiceProvider();
        var services = new ServiceCollection();
        services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<ITenantProvider>(new TestTenantProvider());
        services.AddDbContext<ShopERPDbContext>(o => o.UseInternalServiceProvider(ef).UseSqlite(_connection));
        services.AddScoped<IPriorityStaffEligibilityService, PriorityStaffEligibilityService>();
        _sp = services.BuildServiceProvider();
        using var scope = _sp.CreateScope();
        scope.ServiceProvider.GetRequiredService<ShopERPDbContext>().Database.EnsureCreated();
    }

    public void Dispose()
    {
        _sp.Dispose();
        _connection.Dispose();
    }

    private sealed class TestTenantProvider : ITenantProvider
    {
        public Guid TenantId => TenantA;
        public string? CurrentUser => "test";
        public bool HasTenant => true;
        public void SetTenant(Guid tenantId) { }
    }

    private IServiceScope NewScope() => _sp.CreateScope();

    private static DemoUser SeedUser(ShopERPDbContext db, Guid tenant, string name, UserRole role, bool active = true)
    {
        var u = DemoUser.Create(new TenantId(tenant), $"u_{name}_{Guid.NewGuid():N}", "hash", name, role);
        if (!active) u.Deactivate();
        db.Users.Add(u);
        return u;
    }

    /// <summary>PR-D: eligibility giờ yêu cầu VipStaffAssignment — seed cho user cần eligible.</summary>
    private static void SeedVip(ShopERPDbContext db, Guid tenant, Guid staffUserId)
        => db.VipStaffAssignments.Add(VipStaffAssignment.Create(new TenantId(tenant), staffUserId, Guid.NewGuid()));

    private static Shift SeedShift(ShopERPDbContext db, Guid tenant, Guid staffUserId, bool open = true)
    {
        var s = new Shift(new TenantId(tenant), ShiftType.Morning, staffUserId);
        if (!open) s.Submit("done", 0m, 0m);
        db.Shifts.Add(s);
        return s;
    }

    // ── T7: role/shift/user-state matrix ─────────────────────────────────────

    [Fact(DisplayName = "T7: on-shift Staff+Owner selected; ended shift, inactive user, Guard/Masterchef/StoreKeeper excluded")]
    public async Task T7_Eligibility_Matrix()
    {
        using var scope = NewScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();

        var staffOnShift = SeedUser(db, TenantA, "staffA", UserRole.Staff);
        var ownerOnShift = SeedUser(db, TenantA, "ownerA", UserRole.Owner);
        var staffShiftEnded = SeedUser(db, TenantA, "staffEnded", UserRole.Staff);
        var staffInactive = SeedUser(db, TenantA, "staffInactive", UserRole.Staff, active: false);
        var staffNoShift = SeedUser(db, TenantA, "staffNoShift", UserRole.Staff);
        var guardOnShift = SeedUser(db, TenantA, "guardA", UserRole.Guard);
        var chefOnShift = SeedUser(db, TenantA, "chefA", UserRole.Masterchef);
        var keeperOnShift = SeedUser(db, TenantA, "keeperA", UserRole.StoreKeeper);

        SeedShift(db, TenantA, staffOnShift.Id);
        SeedShift(db, TenantA, ownerOnShift.Id);
        SeedVip(db, TenantA, staffOnShift.Id);
        SeedVip(db, TenantA, ownerOnShift.Id);
        SeedShift(db, TenantA, staffShiftEnded.Id, open: false);
        SeedShift(db, TenantA, staffInactive.Id);         // shift open but user deactivated
        SeedShift(db, TenantA, guardOnShift.Id);
        SeedShift(db, TenantA, chefOnShift.Id);
        SeedShift(db, TenantA, keeperOnShift.Id);
        await db.SaveChangesAsync();

        var svc = scope.ServiceProvider.GetRequiredService<IPriorityStaffEligibilityService>();
        var eligible = await svc.GetEligibleStaffAsync(TenantA, CancellationToken.None);
        var ids = eligible.Select(e => e.StaffUserId).ToList();

        Assert.Contains(staffOnShift.Id, ids);
        Assert.Contains(ownerOnShift.Id, ids);
        Assert.DoesNotContain(staffShiftEnded.Id, ids);
        Assert.DoesNotContain(staffInactive.Id, ids);
        Assert.DoesNotContain(staffNoShift.Id, ids);
        Assert.DoesNotContain(guardOnShift.Id, ids);
        Assert.DoesNotContain(chefOnShift.Id, ids);
        Assert.DoesNotContain(keeperOnShift.Id, ids);

        // IsEligibleAsync agrees with the list.
        Assert.True(await svc.IsEligibleAsync(TenantA, staffOnShift.Id, CancellationToken.None));
        Assert.True(await svc.IsEligibleAsync(TenantA, ownerOnShift.Id, CancellationToken.None));
        Assert.False(await svc.IsEligibleAsync(TenantA, guardOnShift.Id, CancellationToken.None));
        Assert.False(await svc.IsEligibleAsync(TenantA, staffNoShift.Id, CancellationToken.None));
    }

    // ── T8: tenant isolation ─────────────────────────────────────────────────

    [Fact(DisplayName = "T8: tenant B on-shift staff never eligible for tenant A")]
    public async Task T8_Tenant_Isolation()
    {
        using var scope = NewScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();

        var staffA = SeedUser(db, TenantA, "staffA", UserRole.Staff);
        SeedShift(db, TenantA, staffA.Id);

        var staffB = SeedUser(db, TenantB, "staffB", UserRole.Staff);
        var ownerB = SeedUser(db, TenantB, "ownerB", UserRole.Owner);
        SeedShift(db, TenantB, staffB.Id);
        SeedShift(db, TenantB, ownerB.Id);
        // A staff user with a shift in ANOTHER tenant is not eligible in A either.
        SeedShift(db, TenantB, staffA.Id);
        // PR-D: assignments theo tenant — staffA VIP ở cả A lẫn B; staffB/ownerB VIP ở B.
        SeedVip(db, TenantA, staffA.Id);
        SeedVip(db, TenantB, staffA.Id);
        SeedVip(db, TenantB, staffB.Id);
        SeedVip(db, TenantB, ownerB.Id);
        await db.SaveChangesAsync();

        var svc = scope.ServiceProvider.GetRequiredService<IPriorityStaffEligibilityService>();
        var idsA = (await svc.GetEligibleStaffAsync(TenantA, CancellationToken.None))
            .Select(e => e.StaffUserId).ToList();
        var idsB = (await svc.GetEligibleStaffAsync(TenantB, CancellationToken.None))
            .Select(e => e.StaffUserId).ToList();

        Assert.Contains(staffA.Id, idsA);
        Assert.DoesNotContain(staffB.Id, idsA);
        Assert.DoesNotContain(ownerB.Id, idsA);

        Assert.Contains(staffB.Id, idsB);
        Assert.Contains(ownerB.Id, idsB);
        Assert.Contains(staffA.Id, idsB); // staffA holds a shift in B — eligible there
        Assert.False(await svc.IsEligibleAsync(TenantA, staffB.Id, CancellationToken.None));
    }
}
