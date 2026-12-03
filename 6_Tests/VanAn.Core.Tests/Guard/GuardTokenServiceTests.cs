using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services.Guard;
using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.Core.Tests.Guard;

/// <summary>F2 (SRS §4.2, §5.1): GuardTokenService tests.</summary>
public class GuardTokenServiceTests
{
    private static readonly Guid TenantGuid = Guid.NewGuid();
    private static readonly DateTime ForDate = DateTime.UtcNow.Date;

    private readonly Mock<IGuardTokenRepository> _tokens = new();
    private readonly Mock<IGuardDeviceRepository> _devices = new();
    private readonly GuardTokenService _service;

    public GuardTokenServiceTests()
    {
        _tokens.Setup(r => r.GetShortCodesAsync(TenantGuid, ForDate, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<string>());

        _service = new GuardTokenService(_tokens.Object, _devices.Object, NullLogger<GuardTokenService>.Instance);
    }

    private static GuardDevice Device()
    {
        var d = new GuardDevice(new TenantId(TenantGuid), "Cổng", "hash");
        return d;
    }

    [Fact]
    public async Task Reserve_CreatesCountTokens_StatusReserved()
    {
        var device = Device();
        _devices.Setup(r => r.GetByIdAsync(device.Id, TenantGuid, It.IsAny<CancellationToken>())).ReturnsAsync(device);
        _tokens.Setup(r => r.CountReservedAsync(TenantGuid, device.Id, ForDate, It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);

        var result = await _service.ReserveAsync(TenantGuid, device.Id, 5, ForDate);

        Assert.Equal(5, result.Tokens.Count);
        Assert.All(result.Tokens, t => Assert.NotEmpty(t.Token));
        _tokens.Verify(r => r.AddRangeAsync(
            It.Is<IReadOnlyList<GuardToken>>(l => l.Count == 5 && l.All(x => x.Status == GuardTokenStatus.Reserved)),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Reserve_ShortCodes_UniquePerTenantDate()
    {
        var device = Device();
        _devices.Setup(r => r.GetByIdAsync(device.Id, TenantGuid, It.IsAny<CancellationToken>())).ReturnsAsync(device);
        _tokens.Setup(r => r.CountReservedAsync(TenantGuid, device.Id, ForDate, It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);

        var result = await _service.ReserveAsync(TenantGuid, device.Id, 10, ForDate);

        Assert.Equal(10, result.Tokens.Select(t => t.ShortCode).Distinct().Count());
    }

    [Fact]
    public async Task Reserve_ReturnsPlaintextOnce_StoresHashOnly()
    {
        var device = Device();
        _devices.Setup(r => r.GetByIdAsync(device.Id, TenantGuid, It.IsAny<CancellationToken>())).ReturnsAsync(device);
        _tokens.Setup(r => r.CountReservedAsync(TenantGuid, device.Id, ForDate, It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);

        var result = await _service.ReserveAsync(TenantGuid, device.Id, 1, ForDate);
        var plaintext = result.Tokens[0].Token;

        _tokens.Verify(r => r.AddRangeAsync(
            It.Is<IReadOnlyList<GuardToken>>(l => l.All(x => x.TokenHash != plaintext)),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Reserve_ExceedDailyCap_Throws()
    {
        var device = Device();
        _devices.Setup(r => r.GetByIdAsync(device.Id, TenantGuid, It.IsAny<CancellationToken>())).ReturnsAsync(device);
        _tokens.Setup(r => r.CountReservedAsync(TenantGuid, device.Id, ForDate, It.IsAny<CancellationToken>()))
            .ReturnsAsync(500);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.ReserveAsync(TenantGuid, device.Id, 1, ForDate));
    }

    [Fact]
    public async Task Remaining_CountsReservedOnly()
    {
        var device = Device();
        _tokens.Setup(r => r.CountReservedAsync(TenantGuid, device.Id, ForDate, It.IsAny<CancellationToken>()))
            .ReturnsAsync(42);

        var remaining = await _service.GetRemainingAsync(TenantGuid, device.Id, ForDate);

        Assert.Equal(42, remaining);
    }

    [Fact]
    public async Task Consume_ValidToken_MarksConsumed()
    {
        var token = new GuardToken(new TenantId(TenantGuid), Guid.NewGuid(), Guid.NewGuid(),
            GuardCrypto.Hash("tok"), "100001", ForDate, ForDate.AddDays(2));
        _tokens.Setup(r => r.GetByIdAsync(token.Id, TenantGuid, It.IsAny<CancellationToken>())).ReturnsAsync(token);

        await _service.ConsumeAsync(TenantGuid, token.Id, "tok", Guid.NewGuid(), DateTime.UtcNow);

        Assert.Equal(GuardTokenStatus.Consumed, token.Status);
        _tokens.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Consume_ExpiredToken_Throws()
    {
        var token = new GuardToken(new TenantId(TenantGuid), Guid.NewGuid(), Guid.NewGuid(),
            GuardCrypto.Hash("tok"), "100001", ForDate, DateTime.UtcNow.AddMinutes(-1));
        _tokens.Setup(r => r.GetByIdAsync(token.Id, TenantGuid, It.IsAny<CancellationToken>())).ReturnsAsync(token);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.ConsumeAsync(TenantGuid, token.Id, "tok", Guid.NewGuid(), DateTime.UtcNow));
    }

    [Fact]
    public async Task Consume_DoubleSpend_Throws()
    {
        var token = new GuardToken(new TenantId(TenantGuid), Guid.NewGuid(), Guid.NewGuid(),
            GuardCrypto.Hash("tok"), "100001", ForDate, ForDate.AddDays(2));
        token.Consume(Guid.NewGuid(), DateTime.UtcNow);
        _tokens.Setup(r => r.GetByIdAsync(token.Id, TenantGuid, It.IsAny<CancellationToken>())).ReturnsAsync(token);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.ConsumeAsync(TenantGuid, token.Id, "tok", Guid.NewGuid(), DateTime.UtcNow));
    }
}
