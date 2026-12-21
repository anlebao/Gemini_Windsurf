using FluentAssertions;
using Xunit;
using VanAn.Voice.Api.Services;
using VanAn.Voice.Domain;

namespace VanAn.Voice.Tests;

/// <summary>
/// PR4A T17–T20 (task_pr4a §7.2): voice permission seam for context type "priority".
/// PermissionService stays context-agnostic — "priority" flows through IContextVerifier;
/// no counterpart resolver configured → empty target denies closed.
/// </summary>
public class PriorityContextTests
{
    private static (PermissionService Service, CallServiceHarness Harness) Create()
    {
        var harness = new CallServiceHarness();
        var permission = new PermissionService(harness.Store, harness.Features, harness.ContextVerifier, harness.GuestQuota);
        return (permission, harness);
    }

    [Fact]
    public async Task T17_Priority_context_verified_allows_call()
    {
        var (permission, harness) = Create();
        using var _ = harness;
        harness.ContextVerifier.VerifiedTenantId = VoiceIdentities.Tenant;

        var grantId = Guid.NewGuid().ToString();
        var result = await permission.CheckStartCallAsync(
            VoiceIdentities.Customer(VoiceIdentities.UserA), VoiceIdentities.UserB,
            "priority", grantId, DateTime.UtcNow);

        result.Allowed.Should().BeTrue();
        result.TenantId.Should().Be(VoiceIdentities.Tenant);
    }

    [Fact]
    public async Task T17b_Priority_context_verifier_fail_denies()
    {
        var (permission, harness) = Create();
        using var _ = harness;
        harness.ContextVerifier.Fail = true;

        var result = await permission.CheckStartCallAsync(
            VoiceIdentities.Customer(VoiceIdentities.UserA), VoiceIdentities.UserB,
            "priority", Guid.NewGuid().ToString(), DateTime.UtcNow);

        result.Allowed.Should().BeFalse();
        result.Reason.Should().Be(CallEndReason.InvalidContext);
    }

    [Fact]
    public async Task T18_Priority_empty_target_no_counterpart_config_denies()
    {
        // Card §4.4: priority has NO :counterpart SQL — client cannot chat-first resolve.
        // Fake verifier returns empty candidates → empty target → deny closed.
        var (permission, harness) = Create();
        using var _ = harness;
        harness.ContextVerifier.ResolvedCounterparts = Array.Empty<Guid>();
        harness.ContextVerifier.HasGuestCounterpart = false;

        var result = await permission.CheckStartCallAsync(
            VoiceIdentities.Customer(VoiceIdentities.UserA), Guid.Empty,
            "priority", Guid.NewGuid().ToString(), DateTime.UtcNow);

        result.Allowed.Should().BeFalse();
        result.Reason.Should().Be(CallEndReason.InvalidContext);
    }

    [Fact]
    public async Task T19_Chat_context_regression_unchanged()
    {
        // Regression guard §6.4: same fake verifier + chat context → same allow/deny as before.
        var (permission, harness) = Create();
        using var _ = harness;
        harness.ContextVerifier.VerifiedTenantId = VoiceIdentities.Tenant;

        var ok = await permission.CheckStartCallAsync(
            VoiceIdentities.Staff(VoiceIdentities.UserA), VoiceIdentities.UserB,
            "chat", "Shop:tenant:customer", DateTime.UtcNow);
        ok.Allowed.Should().BeTrue();

        harness.ContextVerifier.Fail = true;
        var denied = await permission.CheckStartCallAsync(
            VoiceIdentities.Staff(VoiceIdentities.UserC), VoiceIdentities.UserB,
            "chat", "Shop:tenant:customer", DateTime.UtcNow);
        denied.Allowed.Should().BeFalse();
        denied.Reason.Should().Be(CallEndReason.InvalidContext);
    }

    [Fact]
    public async Task T20_Device_guest_quota_regression()
    {
        // Regression §6: guest zero-barrier quota unchanged by priority work.
        var (permission, harness) = Create();
        using var _ = harness;
        harness.ContextVerifier.VerifiedTenantId = VoiceIdentities.Tenant;
        harness.GuestQuota.HasFreeCall = true;

        var ok = await permission.CheckStartCallAsync(
            VoiceIdentities.Device(VoiceIdentities.UserA), VoiceIdentities.UserB,
            "chat", "Shop:tenant:guest", DateTime.UtcNow);
        ok.Allowed.Should().BeTrue();

        harness.GuestQuota.HasFreeCall = false;
        var denied = await permission.CheckStartCallAsync(
            VoiceIdentities.Device(VoiceIdentities.UserC), VoiceIdentities.UserB,
            "chat", "Shop:tenant:guest", DateTime.UtcNow);
        denied.Allowed.Should().BeFalse();
        denied.Reason.Should().Be(CallEndReason.GuestCallLimit);
    }
}
