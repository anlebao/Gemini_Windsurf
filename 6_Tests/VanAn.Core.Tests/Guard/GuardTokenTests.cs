using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.Core.Tests.Guard;

/// <summary>
/// F1 (SRS_Guard_Offline_First §7.2): GuardToken domain tests.
/// Reserved → Consumed | Expired | Revoked. Consume is one-shot.
/// </summary>
public class GuardTokenTests
{
    private static readonly Guid TenantGuid = Guid.NewGuid();
    private static readonly Guid BatchId = Guid.NewGuid();
    private static readonly Guid DeviceId = Guid.NewGuid();
    private const string TokenHash = "sha256-token-hash";
    private const string ShortCode = "100001";

    private static GuardToken Create(DateTime? expiresAt = null) => new(
        new TenantId(TenantGuid),
        BatchId,
        DeviceId,
        TokenHash,
        ShortCode,
        DateTime.UtcNow.Date,
        expiresAt ?? DateTime.UtcNow.AddHours(24));

    [Fact]
    public void Ctor_SetsIdEqualsBusinessKey()
    {
        var token = Create();
        Assert.Equal(token.GuardTokenId.Value, token.Id);
    }

    [Fact]
    public void Ctor_StatusReserved()
    {
        Assert.Equal(GuardTokenStatus.Reserved, Create().Status);
    }

    [Fact]
    public void Ctor_RequiresTokenHash()
    {
        Assert.Throws<ArgumentException>(() => new GuardToken(
            new TenantId(TenantGuid), BatchId, DeviceId, "", ShortCode,
            DateTime.UtcNow.Date, DateTime.UtcNow.AddHours(1)));
    }

    [Fact]
    public void Ctor_RequiresShortCode()
    {
        Assert.Throws<ArgumentException>(() => new GuardToken(
            new TenantId(TenantGuid), BatchId, DeviceId, TokenHash, "",
            DateTime.UtcNow.Date, DateTime.UtcNow.AddHours(1)));
    }

    [Fact]
    public void Consume_FromReserved_SetsConsumed()
    {
        var token = Create();
        var sessionId = Guid.NewGuid();
        var at = DateTime.UtcNow;

        token.Consume(sessionId, at);

        Assert.Equal(GuardTokenStatus.Consumed, token.Status);
        Assert.Equal(sessionId, token.SessionId);
        Assert.Equal(at, token.ConsumedAt);
    }

    [Fact]
    public void Consume_Twice_Throws()
    {
        var token = Create();
        token.Consume(Guid.NewGuid(), DateTime.UtcNow);

        Assert.Throws<InvalidOperationException>(() =>
            token.Consume(Guid.NewGuid(), DateTime.UtcNow));
    }

    [Fact]
    public void Consume_Expired_Throws()
    {
        var token = Create(DateTime.UtcNow.AddMinutes(-1));

        Assert.Throws<InvalidOperationException>(() =>
            token.Consume(Guid.NewGuid(), DateTime.UtcNow));
    }

    [Fact]
    public void Expire_FromReserved_SetsExpired()
    {
        var token = Create();
        token.Expire();
        Assert.Equal(GuardTokenStatus.Expired, token.Status);
    }

    [Fact]
    public void Revoke_FromReserved_SetsRevoked()
    {
        var token = Create();
        token.Revoke();
        Assert.Equal(GuardTokenStatus.Revoked, token.Status);
    }

    [Fact]
    public void Consume_AfterRevoked_Throws()
    {
        var token = Create();
        token.Revoke();

        Assert.Throws<InvalidOperationException>(() =>
            token.Consume(Guid.NewGuid(), DateTime.UtcNow));
    }
}
