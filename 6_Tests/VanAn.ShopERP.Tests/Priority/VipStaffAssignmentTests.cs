using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Modules.Priority;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Priority;

/// <summary>
/// PR-D: VipStaffAssignment — phân luồng cứng nhân viên VIP.
/// Contract: assign idempotent · unassign soft-delete · revive sau unassign ·
/// eligibility chỉ trả staff có assignment.
/// </summary>
public class VipStaffAssignmentTests : IDisposable
{
    private static readonly Guid TenantA = Guid.NewGuid();
    private static readonly Guid Staff1 = Guid.NewGuid();
    private static readonly Guid Owner1 = Guid.NewGuid();

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;

    private sealed class TestTenantProvider : ITenantProvider
    {
        public Guid TenantId => TenantA;
        public string? CurrentUser => "test";
        public bool HasTenant => true;
        public void SetTenant(Guid tenantId) { }
    }

    public VipStaffAssignmentTests()
    {
        _connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared;Foreign Keys=False");
        _connection.Open();
        var ef = new ServiceCollection().AddEntityFrameworkSqlite().BuildServiceProvider();
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(Microsoft.Extensions.Logging.Abstractions.NullLogger<>));
        services.AddSingleton<ITenantProvider>(new TestTenantProvider());
        services.AddDbContext<ShopERPDbContext>(o => o.UseInternalServiceProvider(ef).UseSqlite(_connection));
        services.AddScoped<IVipStaffAssignmentService, VipStaffAssignmentService>();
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

    private IServiceScope NewScope() => _sp.CreateScope();

    private static IVipStaffAssignmentService Svc(IServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IVipStaffAssignmentService>();

    [Fact(DisplayName = "PR-D T1: assign → id trong vip set; unassign → ra khỏi set")]
    public async Task T1_Assign_Unassign_RoundTrip()
    {
        using var scope = NewScope();
        var svc = Svc(scope);
        (await svc.AssignAsync(TenantA, Staff1, Owner1, default)).Should().BeTrue();
        (await svc.GetVipStaffIdsAsync(TenantA, default)).Should().Contain(Staff1);
        (await svc.UnassignAsync(TenantA, Staff1, default)).Should().BeTrue();
        (await svc.GetVipStaffIdsAsync(TenantA, default)).Should().NotContain(Staff1);
    }

    [Fact(DisplayName = "PR-D T2: assign lặp → idempotent no-op, không duplicate row")]
    public async Task T2_Assign_Idempotent()
    {
        using var scope = NewScope();
        var svc = Svc(scope);
        (await svc.AssignAsync(TenantA, Staff1, Owner1, default)).Should().BeTrue();
        (await svc.AssignAsync(TenantA, Staff1, Owner1, default)).Should().BeFalse(); // no-op
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        (await db.VipStaffAssignments.IgnoreQueryFilters().CountAsync()).Should().Be(1);
    }

    [Fact(DisplayName = "PR-D T3: re-assign sau unassign → revive row cũ, không vi phạm unique index")]
    public async Task T3_Reassign_Revives()
    {
        using var scope = NewScope();
        var svc = Svc(scope);
        await svc.AssignAsync(TenantA, Staff1, Owner1, default);
        await svc.UnassignAsync(TenantA, Staff1, default);
        (await svc.AssignAsync(TenantA, Staff1, Owner1, default)).Should().BeTrue();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        (await db.VipStaffAssignments.IgnoreQueryFilters().CountAsync()).Should().Be(1); // vẫn 1 row
        (await svc.GetVipStaffIdsAsync(TenantA, default)).Should().Contain(Staff1);
    }

    [Fact(DisplayName = "PR-D T4: eligibility — staff không assignment → không eligible dù đang trong ca")]
    public async Task T4_Eligibility_HardFilter()
    {
        using var scope = NewScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();

        // Seed user + shift đang mở nhưng KHÔNG có assignment
        var user = VanAn.Shared.Domain.Aggregates.UserAggregate.DemoUser.Create(
            new TenantId(TenantA), $"u_{Guid.NewGuid():N}", "hash", "Staff Mot", VanAn.Shared.Domain.Aggregates.UserAggregate.UserRole.Staff);
        db.Users.Add(user);
        db.Shifts.Add(new Shift(new TenantId(TenantA), ShiftType.Morning, user.Id));
        await db.SaveChangesAsync();

        var eligibility = scope.ServiceProvider.GetRequiredService<IPriorityStaffEligibilityService>();
        (await eligibility.IsEligibleAsync(TenantA, user.Id, default)).Should().BeFalse("chưa có VIP assignment");

        // Gán VIP → eligible
        var svc = Svc(scope);
        await svc.AssignAsync(TenantA, user.Id, Owner1, default);
        (await eligibility.IsEligibleAsync(TenantA, user.Id, default)).Should().BeTrue("đã có VIP assignment + trong ca");
    }

    [Fact(DisplayName = "PR-D T5: unassign xong → eligibility tắt ngay (không grace)")]
    public async Task T5_Unassign_ImmediateIneligible()
    {
        using var scope = NewScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        var user = VanAn.Shared.Domain.Aggregates.UserAggregate.DemoUser.Create(
            new TenantId(TenantA), $"u_{Guid.NewGuid():N}", "hash", "Staff Mot", VanAn.Shared.Domain.Aggregates.UserAggregate.UserRole.Staff);
        db.Users.Add(user);
        db.Shifts.Add(new Shift(new TenantId(TenantA), ShiftType.Morning, user.Id));
        await db.SaveChangesAsync();

        var svc = Svc(scope);
        var eligibility = scope.ServiceProvider.GetRequiredService<IPriorityStaffEligibilityService>();
        await svc.AssignAsync(TenantA, user.Id, Owner1, default);
        (await eligibility.IsEligibleAsync(TenantA, user.Id, default)).Should().BeTrue();
        await svc.UnassignAsync(TenantA, user.Id, default);
        (await eligibility.IsEligibleAsync(TenantA, user.Id, default)).Should().BeFalse();
    }
}
