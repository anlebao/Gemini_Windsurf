using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Guard;
using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.Core.Tests.Guard;

/// <summary>F2 (SRS §4.4, §5.1): GuardSyncService batch sync tests.</summary>
public class GuardSyncServiceTests
{
    private static readonly Guid TenantGuid = Guid.NewGuid();
    private static readonly Guid DeviceGuid = Guid.NewGuid();
    private static readonly DateTime ForDate = DateTime.UtcNow.Date;

    private readonly Mock<IGuardTokenRepository> _tokens = new();
    private readonly Mock<IVehicleSessionRepository> _sessions = new();
    private readonly Mock<IR2StorageService> _r2 = new();
    private readonly GuardSyncService _service;

    public GuardSyncServiceTests()
    {
        _r2.Setup(r => r.GenerateKey(It.IsAny<string>(), It.IsAny<Guid>()))
            .Returns("plates/test/photo.jpg");
        _r2.Setup(r => r.UploadObjectAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(true);

        _service = new GuardSyncService(
            _tokens.Object, _sessions.Object, _r2.Object, NullLogger<GuardSyncService>.Instance);
    }

    private static GuardToken Token(string plaintext = "tok", int expiresInDays = 2) =>
        new(new TenantId(TenantGuid), Guid.NewGuid(), DeviceGuid,
            GuardCrypto.Hash(plaintext), "100001", ForDate, ForDate.AddDays(expiresInDays));

    private static GuardSyncItem Item(GuardToken token, string plaintext = "tok", bool checkout = false, int offsetMs = 0) =>
        new(Guid.NewGuid(), token.Id, plaintext, "51F-12345",
            DateTime.UtcNow, offsetMs, checkout, checkout ? DateTime.UtcNow : null, null);

    private void SetupToken(GuardToken token) =>
        _tokens.Setup(r => r.GetByIdAsync(token.Id, TenantGuid, It.IsAny<CancellationToken>()))
            .ReturnsAsync(token);

    [Fact]
    public async Task Sync_HappyPath_CreatesVehicleSession()
    {
        var token = Token();
        SetupToken(token);
        VehicleSession? created = null;
        _sessions.Setup(r => r.AddAsync(It.IsAny<VehicleSession>(), It.IsAny<CancellationToken>()))
            .Callback<VehicleSession, CancellationToken>((s, _) => created = s);

        var result = await _service.SyncAsync(TenantGuid, DeviceGuid, new[] { Item(token) });

        Assert.Single(result.Items);
        Assert.Equal(GuardSyncItemStatus.Created, result.Items[0].Status);
        Assert.NotNull(created);
        Assert.Equal(GuardTokenStatus.Consumed, token.Status);
        _sessions.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Sync_SameToken_IsIdempotent()
    {
        var token = Token();
        var existingSessionId = Guid.NewGuid();
        token.Consume(existingSessionId, DateTime.UtcNow);
        SetupToken(token);

        var result = await _service.SyncAsync(TenantGuid, DeviceGuid, new[] { Item(token) });

        Assert.Equal(GuardSyncItemStatus.Duplicate, result.Items[0].Status);
        Assert.Equal(existingSessionId, result.Items[0].SessionId);
        _sessions.Verify(r => r.AddAsync(It.IsAny<VehicleSession>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Sync_InvalidToken_ReturnsInvalidToken()
    {
        var token = Token("right");
        SetupToken(token);

        var result = await _service.SyncAsync(TenantGuid, DeviceGuid, new[] { Item(token, "wrong") });

        Assert.Equal(GuardSyncItemStatus.InvalidToken, result.Items[0].Status);
    }

    [Fact]
    public async Task Sync_TokenAlreadyConsumed_ReturnsDuplicate()
    {
        var token = Token();
        token.Consume(Guid.NewGuid(), DateTime.UtcNow);
        SetupToken(token);

        var result = await _service.SyncAsync(TenantGuid, DeviceGuid, new[] { Item(token) });

        Assert.Equal(GuardSyncItemStatus.Duplicate, result.Items[0].Status);
    }

    [Fact]
    public async Task Sync_ExpiredToken_ReturnsExpired()
    {
        var token = Token(expiresInDays: 1);
        token.Expire();
        SetupToken(token);

        var result = await _service.SyncAsync(TenantGuid, DeviceGuid, new[] { Item(token) });

        Assert.Equal(GuardSyncItemStatus.Expired, result.Items[0].Status);
    }

    [Fact]
    public async Task Sync_PartialBatch_ReturnsPerItemResults()
    {
        var ok = Token();
        var bad = Token("other");
        SetupToken(ok);
        SetupToken(bad);

        var result = await _service.SyncAsync(TenantGuid, DeviceGuid,
            new[] { Item(ok), Item(bad, "wrong") });

        Assert.Equal(2, result.Items.Count);
        Assert.Equal(GuardSyncItemStatus.Created, result.Items[0].Status);
        Assert.Equal(GuardSyncItemStatus.InvalidToken, result.Items[1].Status);
    }

    [Fact]
    public async Task Sync_CrossTenantToken_Rejected()
    {
        // Repository filters by tenant → null = token không thuộc tenant này.
        _tokens.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), TenantGuid, It.IsAny<CancellationToken>()))
            .ReturnsAsync((GuardToken?)null);

        var result = await _service.SyncAsync(TenantGuid, DeviceGuid,
            new[] { Item(Token()) });

        Assert.Equal(GuardSyncItemStatus.InvalidToken, result.Items[0].Status);
    }

    [Fact]
    public async Task Sync_ClockOffset_AppliedToConsumedAt()
    {
        var token = Token();
        SetupToken(token);
        var issuedAtLocal = DateTime.UtcNow;
        var item = new GuardSyncItem(Guid.NewGuid(), token.Id, "tok", "51F-12345",
            issuedAtLocal, 120_000, false, null, null);

        await _service.SyncAsync(TenantGuid, DeviceGuid, new[] { item });

        Assert.NotNull(token.ConsumedAt);
        Assert.Equal(issuedAtLocal.AddMilliseconds(-120_000), token.ConsumedAt!.Value, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task Sync_Photos_UploadedAfterSession()
    {
        var token = Token();
        SetupToken(token);
        VehicleSession? created = null;
        _sessions.Setup(r => r.AddAsync(It.IsAny<VehicleSession>(), It.IsAny<CancellationToken>()))
            .Callback<VehicleSession, CancellationToken>((s, _) => created = s);
        var item = Item(token) with
        {
            Photos = new[] { new GuardSyncPhoto("plate", "base64jpeg", "image/jpeg") }
        };

        await _service.SyncAsync(TenantGuid, DeviceGuid, new[] { item });

        _r2.Verify(r => r.UploadObjectAsync("plates/test/photo.jpg", "base64jpeg", "image/jpeg"), Times.Once);
        Assert.Equal("plates/test/photo.jpg", created!.PlatePhotoKey);
    }

    [Fact]
    public async Task Sync_BatchOver50_Throws()
    {
        var items = Enumerable.Range(0, 51)
            .Select(_ => Item(Token()))
            .ToList();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            _service.SyncAsync(TenantGuid, DeviceGuid, items));
    }
}
