using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Priority;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.SystemSettingAggregate;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Services;
using Xunit;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR6A TDD — 2-level mechanism gate (SRS v2.1 D-TGL1/TGL3): global AND tenant resolution,
/// fail-closed defaults, platform-level bypass tenant, cache invalidation, D-TGL3 default table.
/// Real SQLite shared-cache in-memory — never EF InMemory.
/// </summary>
public class PriorityMechanismGateTests
{
    private static readonly Guid TenantA = Guid.Parse("20000000-0000-0000-0000-0000000000a1");
    private static readonly Guid AdminUser = Guid.Parse("90000000-0000-0000-0000-000000000001");

    private static (TestContextScope Scope, PriorityMechanismGate Gate, ShopFeatureSettingsService TenantSettings) CreateGate()
    {
        var scope = VanAnDbContextTestFactory.Create();
        var cache = new MemoryCache(new MemoryCacheOptions());
        var tenantSettings = new ShopFeatureSettingsService(scope.Context, NullLogger<ShopFeatureSettingsService>.Instance);
        var gate = new PriorityMechanismGate(scope.Context, tenantSettings, cache);
        return (scope, gate, tenantSettings);
    }

    private static async Task SetGlobalRawAsync(TestContextScope scope, PriorityMechanism mechanism, bool enabled)
    {
        scope.Context.SystemSettings.Add(new SystemSetting(
            new TenantId(Guid.Empty), $"Priority:Global:{mechanism}:Enabled", enabled ? "true" : "false"));
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();
    }

    private static async Task SetTenantFlagsAsync(
        ShopFeatureSettingsService svc, Guid tenantId,
        bool? booking = null, bool? nfc = null, bool? geo = null, bool? staffInit = null, bool? staffOnb = null)
    {
        var dto = await svc.GetSettingsAsync(tenantId);
        dto.Priority_CheckinBooking_Enabled = booking;
        dto.Priority_CheckinNfc_Enabled = nfc;
        dto.Priority_CheckinGeofencePrompt_Enabled = geo;
        dto.Priority_CheckinStaffInitiated_Enabled = staffInit;
        dto.Priority_StaffAssistedOnboarding_Enabled = staffOnb;
        await svc.UpdateSettingsAsync(tenantId, dto);
    }

    // ── T1: global OFF thắng tenant ON (kill-switch) ─────────────────

    [Fact(DisplayName = "PR6A-T1a: global OFF + tenant ON → inactive (kill-switch thắng)")]
    public async Task GlobalOff_TenantOn_Inactive()
    {
        var (scope, gate, tenants) = CreateGate();
        await SetGlobalRawAsync(scope, PriorityMechanism.CheckinBooking, false);
        await SetTenantFlagsAsync(tenants, TenantA, booking: true);

        (await gate.IsActiveAsync(PriorityMechanism.CheckinBooking, TenantA)).Should().BeFalse();
    }

    [Fact(DisplayName = "PR6A-T1b: global OFF explicit + tenant default-ON unset → inactive")]
    public async Task GlobalOff_TenantUnset_Inactive()
    {
        var (scope, gate, _) = CreateGate();
        await SetGlobalRawAsync(scope, PriorityMechanism.CheckinBooking, false);

        (await gate.IsActiveAsync(PriorityMechanism.CheckinBooking, TenantA)).Should().BeFalse();
    }

    // ── T2: global ON + tenant OFF/unset ─────────────────────────────

    [Fact(DisplayName = "PR6A-T2a: global ON + tenant OFF explicit → inactive")]
    public async Task GlobalOn_TenantOff_Inactive()
    {
        var (scope, gate, tenants) = CreateGate();
        await SetGlobalRawAsync(scope, PriorityMechanism.CheckinBooking, true);
        await SetTenantFlagsAsync(tenants, TenantA, booking: false);

        (await gate.IsActiveAsync(PriorityMechanism.CheckinBooking, TenantA)).Should().BeFalse();
    }

    [Fact(DisplayName = "PR6A-T2b: global ON + tenant unset, mechanism tenant-default-ON (CheckinBooking) → active")]
    public async Task GlobalOn_TenantUnset_DefaultOn_Active()
    {
        var (scope, gate, _) = CreateGate();
        await SetGlobalRawAsync(scope, PriorityMechanism.CheckinBooking, true);

        (await gate.IsActiveAsync(PriorityMechanism.CheckinBooking, TenantA)).Should().BeTrue();
    }

    [Fact(DisplayName = "PR6A-T2c: global ON + tenant unset, mechanism tenant-default-OFF (CheckinGeofencePrompt) → inactive")]
    public async Task GlobalOn_TenantUnset_DefaultOff_Inactive()
    {
        var (scope, gate, _) = CreateGate();
        await SetGlobalRawAsync(scope, PriorityMechanism.CheckinGeofencePrompt, true);

        (await gate.IsActiveAsync(PriorityMechanism.CheckinGeofencePrompt, TenantA)).Should().BeFalse();
    }

    // ── T3: global ON + tenant ON → active ───────────────────────────

    [Fact(DisplayName = "PR6A-T3: global ON + tenant ON → active (cả tenant-default-OFF mechanism)")]
    public async Task GlobalOn_TenantOn_Active()
    {
        var (scope, gate, tenants) = CreateGate();
        await SetGlobalRawAsync(scope, PriorityMechanism.CheckinGeofencePrompt, true);
        await SetTenantFlagsAsync(tenants, TenantA, geo: true);

        (await gate.IsActiveAsync(PriorityMechanism.CheckinGeofencePrompt, TenantA)).Should().BeTrue();
    }

    // ── T4: cache invalidation sau SetGlobal ─────────────────────────

    [Fact(DisplayName = "PR6A-T4: SetGlobal invalidate cache — read sau write phản ánh ngay, không chờ TTL")]
    public async Task SetGlobal_InvalidatesPlatformCache()
    {
        var (_, gate, _) = CreateGate();

        // đọc lần 1 — cache default false (Subscription global default OFF)
        (await gate.IsActiveAsync(PriorityMechanism.Subscription)).Should().BeFalse();

        await gate.SetGlobalAsync(PriorityMechanism.Subscription, true, AdminUser);

        (await gate.IsActiveAsync(PriorityMechanism.Subscription)).Should().BeTrue();
    }

    // ── T7: platform-level ignore tenant ─────────────────────────────

    [Fact(DisplayName = "PR6A-T7: platform-level mechanism (Subscription) không đọc tenant toggle — active kể cả tenantId null")]
    public async Task PlatformLevel_IgnoresTenant()
    {
        var (scope, gate, _) = CreateGate();
        await SetGlobalRawAsync(scope, PriorityMechanism.Subscription, true);

        (await gate.IsActiveAsync(PriorityMechanism.Subscription, tenantId: null)).Should().BeTrue();
        (await gate.IsActiveAsync(PriorityMechanism.Subscription, TenantA)).Should().BeTrue();
    }

    // ── fail-closed + defaults ───────────────────────────────────────

    [Fact(DisplayName = "PR6A-T8a: tenant-scoped mechanism không có tenantId → fail-closed false")]
    public async Task TenantScoped_NoTenantId_FailClosed()
    {
        var (scope, gate, _) = CreateGate();
        await SetGlobalRawAsync(scope, PriorityMechanism.CheckinBooking, true);

        (await gate.IsActiveAsync(PriorityMechanism.CheckinBooking, tenantId: null)).Should().BeFalse();
    }

    [Fact(DisplayName = "PR6A-T8b: D-TGL3 defaults — không row nào: CheckinBooking/NFC active, Subscription/VipTicket/StaffInitiated/StaffOnboarding inactive")]
    public async Task Defaults_Match_DTGL3()
    {
        var (_, gate, _) = CreateGate();

        // global default ON + tenant default ON → active
        (await gate.IsActiveAsync(PriorityMechanism.CheckinBooking, TenantA)).Should().BeTrue();
        (await gate.IsActiveAsync(PriorityMechanism.CheckinNfc, TenantA)).Should().BeTrue();
        // geofence prompt: global ON nhưng tenant default OFF → inactive
        (await gate.IsActiveAsync(PriorityMechanism.CheckinGeofencePrompt, TenantA)).Should().BeFalse();
        // global default OFF → inactive bất kể tenant
        (await gate.IsActiveAsync(PriorityMechanism.Subscription, TenantA)).Should().BeFalse();
        (await gate.IsActiveAsync(PriorityMechanism.VipTicket, TenantA)).Should().BeFalse();
        (await gate.IsActiveAsync(PriorityMechanism.CheckinStaffInitiated, TenantA)).Should().BeFalse();
        (await gate.IsActiveAsync(PriorityMechanism.StaffAssistedOnboarding, TenantA)).Should().BeFalse();
    }

    // ── GetStates + audit metadata ───────────────────────────────────

    [Fact(DisplayName = "PR6A-T9: GetStates trả đủ 7 mechanisms + audit metadata sau SetGlobal")]
    public async Task GetStates_ReturnsAllWithAudit()
    {
        var (_, gate, tenants) = CreateGate();
        await gate.SetGlobalAsync(PriorityMechanism.CheckinBooking, false, AdminUser);
        await SetTenantFlagsAsync(tenants, TenantA, booking: true);

        var states = await gate.GetStatesAsync(TenantA);

        states.Should().HaveCount(7);
        var booking = states.Single(s => s.Mechanism == PriorityMechanism.CheckinBooking);
        booking.GlobalEnabled.Should().BeFalse();
        booking.GlobalIsDefault.Should().BeFalse(); // có row — không phải default
        booking.TenantEnabled.Should().BeTrue();
        booking.EffectiveActive.Should().BeFalse(); // global OFF thắng
        booking.GlobalUpdatedBy.Should().Be(AdminUser);
        booking.GlobalUpdatedAt.Should().NotBeNull();

        var subscription = states.Single(s => s.Mechanism == PriorityMechanism.Subscription);
        subscription.IsPlatformLevel.Should().BeTrue();
        subscription.TenantEnabled.Should().BeNull(); // platform-level không có tenant toggle
    }

    [Fact(DisplayName = "PR6A-T10: partial tenant update — đổi 1 flag không clobber các flag khác (null-preserve)")]
    public async Task PartialTenantUpdate_PreservesOthers()
    {
        var (_, _, tenants) = CreateGate();
        await SetTenantFlagsAsync(tenants, TenantA, booking: true, nfc: false, geo: true);

        // update lại chỉ 1 field — các field khác null trong payload mới
        var dto = await tenants.GetSettingsAsync(TenantA);
        dto.Priority_CheckinBooking_Enabled = false;
        dto.Priority_CheckinNfc_Enabled = null;
        dto.Priority_CheckinGeofencePrompt_Enabled = null;
        dto.Priority_CheckinStaffInitiated_Enabled = null;
        dto.Priority_StaffAssistedOnboarding_Enabled = null;
        await tenants.UpdateSettingsAsync(TenantA, dto);

        var after = await tenants.GetSettingsAsync(TenantA);
        after.Priority_CheckinBooking_Enabled.Should().BeFalse(); // đổi
        after.Priority_CheckinNfc_Enabled.Should().BeFalse();     // preserve false cũ
        after.Priority_CheckinGeofencePrompt_Enabled.Should().BeTrue(); // preserve true cũ
    }
}
