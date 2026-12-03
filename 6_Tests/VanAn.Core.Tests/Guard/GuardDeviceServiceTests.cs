using System.Security.Claims;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Guard;
using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.Core.Tests.Guard;

/// <summary>F2 (SRS §4.1, §5.1): GuardDeviceService tests.</summary>
public class GuardDeviceServiceTests
{
    private static readonly Guid TenantGuid = Guid.NewGuid();
    private static readonly Guid DeviceGuid = Guid.NewGuid();

    private readonly Mock<IGuardDeviceRepository> _repo = new();
    private readonly Mock<IJwtTokenService> _jwt = new();
    private readonly GuardDeviceService _service;

    public GuardDeviceServiceTests()
    {
        _jwt.Setup(j => j.GenerateToken(
                It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid>(),
                It.IsAny<IEnumerable<Claim>?>(), It.IsAny<int?>(), It.IsAny<TimeSpan?>()))
            .Returns("device-jwt");

        _service = new GuardDeviceService(_repo.Object, _jwt.Object, NullLogger<GuardDeviceService>.Instance);
    }

    private static GuardDevice Device(string key) =>
        new(new TenantId(TenantGuid), "Cổng vào", GuardCrypto.Hash(key));

    [Fact]
    public async Task Create_ReturnsPairingKeyOnce_StoresHashOnly()
    {
        _repo.Setup(r => r.GetByNameAsync("Cổng vào", TenantGuid, It.IsAny<CancellationToken>()))
            .ReturnsAsync((GuardDevice?)null);

        var result = await _service.CreateAsync(TenantGuid, "Cổng vào");

        Assert.NotEqual(Guid.Empty, result.DeviceId);
        Assert.NotEmpty(result.PairingKey);
        _repo.Verify(r => r.AddAsync(It.Is<GuardDevice>(d => d.KeyHash != result.PairingKey), It.IsAny<CancellationToken>()), Times.Once);
        _repo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Create_DuplicateName_Throws()
    {
        _repo.Setup(r => r.GetByNameAsync("Cổng vào", TenantGuid, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Device("k"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.CreateAsync(TenantGuid, "Cổng vào"));
    }

    [Fact]
    public async Task Pair_ValidKey_ReturnsDeviceToken()
    {
        const string key = "pairing-key";
        var device = Device(key);
        _repo.Setup(r => r.GetByIdAsync(device.Id, It.IsAny<CancellationToken>())).ReturnsAsync(device);

        var result = await _service.PairAsync(device.Id, key);

        Assert.Equal("device-jwt", result.Token);
        Assert.True(result.ExpiresAt > DateTime.UtcNow);
    }

    [Fact]
    public async Task Pair_InvalidKey_Throws()
    {
        var device = Device("right-key");
        _repo.Setup(r => r.GetByIdAsync(device.Id, It.IsAny<CancellationToken>())).ReturnsAsync(device);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.PairAsync(device.Id, "wrong-key"));
    }

    [Fact]
    public async Task Pair_DisabledDevice_Throws()
    {
        const string key = "pairing-key";
        var device = Device(key);
        device.Disable();
        _repo.Setup(r => r.GetByIdAsync(device.Id, It.IsAny<CancellationToken>())).ReturnsAsync(device);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.PairAsync(device.Id, key));
    }

    [Fact]
    public async Task Revoke_DisablesDevice()
    {
        var device = Device("k");
        _repo.Setup(r => r.GetByIdAsync(device.Id, TenantGuid, It.IsAny<CancellationToken>())).ReturnsAsync(device);

        await _service.RevokeAsync(TenantGuid, device.Id);

        Assert.False(device.IsEnabled);
        _repo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Heartbeat_UpdatesLastSeen()
    {
        var device = Device("k");
        _repo.Setup(r => r.GetByIdAsync(device.Id, TenantGuid, It.IsAny<CancellationToken>())).ReturnsAsync(device);

        await _service.HeartbeatAsync(TenantGuid, device.Id);

        Assert.NotNull(device.LastSeenAt);
        _repo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CrossTenant_Device_NotFound()
    {
        _repo.Setup(r => r.GetByIdAsync(DeviceGuid, TenantGuid, It.IsAny<CancellationToken>()))
            .ReturnsAsync((GuardDevice?)null);

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.RevokeAsync(TenantGuid, DeviceGuid));
    }
}
