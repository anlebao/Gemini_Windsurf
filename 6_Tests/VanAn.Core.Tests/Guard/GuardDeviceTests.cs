using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.Core.Tests.Guard;

/// <summary>
/// F1 (SRS_Guard_Offline_First §7.1): GuardDevice domain tests.
/// Pure domain — no infrastructure.
/// </summary>
public class GuardDeviceTests
{
    private static readonly Guid TenantGuid = Guid.NewGuid();
    private const string Name = "Cổng vào 1";
    private const string KeyHash = "sha256-key-hash";

    private static GuardDevice Create() => new(new TenantId(TenantGuid), Name, KeyHash);

    [Fact]
    public void Ctor_SetsIdEqualsBusinessKey()
    {
        var device = Create();
        Assert.Equal(device.GuardDeviceId.Value, device.Id);
    }

    [Fact]
    public void Ctor_RequiresName()
    {
        Assert.Throws<ArgumentException>(() =>
            new GuardDevice(new TenantId(TenantGuid), " ", KeyHash));
    }

    [Fact]
    public void Ctor_RequiresKeyHash()
    {
        Assert.Throws<ArgumentException>(() =>
            new GuardDevice(new TenantId(TenantGuid), Name, ""));
    }

    [Fact]
    public void Ctor_SetsEnabledAndPairedAt()
    {
        var device = Create();
        Assert.True(device.IsEnabled);
        Assert.NotEqual(default, device.PairedAt);
        Assert.Null(device.LastSeenAt);
        Assert.Null(device.LastSyncAt);
    }

    [Fact]
    public void Touch_UpdatesLastSeenAt()
    {
        var device = Create();
        var at = DateTime.UtcNow;
        device.Touch(at);
        Assert.Equal(at, device.LastSeenAt);
    }

    [Fact]
    public void MarkSynced_UpdatesLastSyncAt()
    {
        var device = Create();
        var at = DateTime.UtcNow;
        device.MarkSynced(at);
        Assert.Equal(at, device.LastSyncAt);
    }

    [Fact]
    public void Disable_SetsIsEnabledFalse()
    {
        var device = Create();
        device.Disable();
        Assert.False(device.IsEnabled);
    }

    [Fact]
    public void Enable_SetsIsEnabledTrue()
    {
        var device = Create();
        device.Disable();
        device.Enable();
        Assert.True(device.IsEnabled);
    }
}
