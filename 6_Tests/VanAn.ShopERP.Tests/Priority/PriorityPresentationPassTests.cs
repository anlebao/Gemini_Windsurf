using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Services;
using VanAn.ShopERP.Modules.Priority;
using Xunit;

namespace VanAn.ShopERP.Tests.Priority;

/// <summary>
/// PR2C §3.5 (T14, T15, T23): presentation pass — IDataProtection purpose
/// "PriorityPresentationPass.v1", TTL 120s, opaque token (không customerId plaintext),
/// QR PNG via QrCodeService ECC-Q; validate fail-chung cho tampered/expired/wrong-purpose;
/// rate guard per partition.
/// </summary>
public class PriorityPresentationPassTests
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid CustomerX = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly ServiceProvider _sp;

    public PriorityPresentationPassTests()
    {
        var services = new ServiceCollection();
        services.AddDataProtection();
        services.AddMemoryCache();
        _sp = services.BuildServiceProvider();
    }

    private PriorityPresentationPassService NewService(TimeProvider? clock = null)
        => new(
            _sp.GetRequiredService<IDataProtectionProvider>(),
            new QrCodeService(),
            clock ?? TimeProvider.System,
            NullLogger<PriorityPresentationPassService>.Instance);

    private sealed class FakeClock(DateTime now) : TimeProvider
    {
        private DateTime _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now += delta;
    }

    // ── T14: mint → opaque token, TTL 120, prefix, PNG hợp lệ ────────────────

    [Fact(DisplayName = "T14: pass mint → token opaque, TTL 120s, prefix đúng, qrImageDataUri PNG, no PII plaintext")]
    public async Task T14_Mint_Pass()
    {
        var sut = NewService();
        var pass = await sut.IssueAsync(TenantA, CustomerX, CancellationToken.None);

        pass.TtlSeconds.Should().Be(120);
        pass.PassToken.Should().NotBeNullOrWhiteSpace();
        pass.QrPayload.Should().StartWith("vanan-priority-pass:v1:");
        pass.QrPayload.Should().EndWith(pass.PassToken);
        pass.ExpiresAtUtc.Should().BeCloseTo(DateTime.UtcNow.AddSeconds(120), TimeSpan.FromSeconds(10));

        // QR là PNG thật (magic bytes).
        pass.QrImageDataUri.Should().StartWith("data:image/png;base64,");
        var pngBytes = Convert.FromBase64String(pass.QrImageDataUri["data:image/png;base64,".Length..]);
        pngBytes[0].Should().Be(0x89);
        pngBytes[1].Should().Be(0x50); // 'P'
        pngBytes[2].Should().Be(0x4E); // 'N'
        pngBytes[3].Should().Be(0x47); // 'G'

        // Opaque — token/payload không chứa customerId plaintext hay customer token.
        pass.PassToken.Should().NotContain(CustomerX.ToString());
        pass.QrPayload.Should().NotContain(CustomerX.ToString());
        pass.QrPayload.Should().NotContain("0909");
    }

    [Fact(DisplayName = "T14b: validate roundtrip — token + prefixed payload đều resolve")]
    public async Task T14b_Validate_Roundtrip()
    {
        var sut = NewService();
        var pass = await sut.IssueAsync(TenantA, CustomerX, CancellationToken.None);

        var fromPayload = sut.Validate(pass.QrPayload);
        fromPayload.Result.Should().Be(PriorityPassValidation.Valid);
        fromPayload.Claims.Should().NotBeNull();
        fromPayload.Claims!.CustomerId.Should().Be(CustomerX);
        fromPayload.Claims.TenantId.Should().Be(TenantA);
        fromPayload.Claims.Nonce.Should().NotBe(Guid.Empty);

        var fromToken = sut.Validate(pass.PassToken);
        fromToken.Result.Should().Be(PriorityPassValidation.Valid);
    }

    // ── T15: tampered/expired/wrong-purpose → fail chung ─────────────────────

    [Theory(DisplayName = "T15: null/empty/garbage/tampered/wrong-prefix → Invalid, không leak chi tiết")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-a-token")]
    [InlineData("vanan-priority-pass:v1:")]
    [InlineData("vanan-priority-pass:v1:%%%-bad-b64")]
    [InlineData("vanan-priority-pass:v2:whatever")] // wrong version prefix → chuỗi thô không phải token
    public void T15_Invalid_Inputs(string? input)
    {
        var sut = NewService();
        var result = sut.Validate(input);
        result.Result.Should().Be(PriorityPassValidation.Invalid);
        result.Claims.Should().BeNull();
    }

    [Fact(DisplayName = "T15b: tampered ciphertext → Invalid")]
    public async Task T15b_Tampered()
    {
        var sut = NewService();
        var pass = await sut.IssueAsync(TenantA, CustomerX, CancellationToken.None);
        var tampered = pass.PassToken[..^4] + "AAAA";
        sut.Validate(tampered).Result.Should().Be(PriorityPassValidation.Invalid);
    }

    [Fact(DisplayName = "T15c: protected bằng purpose khác → Invalid (purpose isolation)")]
    public async Task T15c_WrongPurpose()
    {
        var protector = _sp.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("SomeOtherPurpose.v1");
        var foreignToken = protector.Protect("{\"customerId\":\"" + CustomerX + "\"}");

        var sut = NewService();
        sut.Validate($"vanan-priority-pass:v1:{foreignToken}")
            .Result.Should().Be(PriorityPassValidation.Invalid);
    }

    [Fact(DisplayName = "T15d: expired pass → Expired (phân biệt cho staff UX; vẫn deny)")]
    public async Task T15d_Expired()
    {
        var clock = new FakeClock(DateTime.UtcNow);
        var sut = NewService(clock);
        var pass = await sut.IssueAsync(TenantA, CustomerX, CancellationToken.None);

        clock.Advance(TimeSpan.FromSeconds(121));
        sut.Validate(pass.QrPayload).Result.Should().Be(PriorityPassValidation.Expired);
    }

    // ── T23: rate guard ──────────────────────────────────────────────────────

    [Fact(DisplayName = "T23: PriorityPassRateLimiter — quá limit partition → deny; partition khác vẫn OK")]
    public void T23_Rate_Guard()
    {
        var limiter = new PriorityPassRateLimiter(
            _sp.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>(),
            TimeProvider.System);

        for (var i = 0; i < 5; i++)
            limiter.TryAcquire("cust:c1:t1", limit: 5, TimeSpan.FromMinutes(1)).Should().BeTrue();
        limiter.TryAcquire("cust:c1:t1", limit: 5, TimeSpan.FromMinutes(1)).Should().BeFalse();
        limiter.TryAcquire("staff:s1:t1", limit: 5, TimeSpan.FromMinutes(1)).Should().BeTrue();
    }
}
