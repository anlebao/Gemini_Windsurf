using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Modules.Priority;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using Xunit;

namespace VanAn.ShopERP.Tests.Priority;

/// <summary>
/// PR-B: PriorityBootstrapToken — magic QR onboarding cho khách lần đầu tại quầy.
/// Contract: raw token chỉ trả 1 lần lúc mint · DB chỉ lưu SHA256 hash ·
/// single-use (consume lần 2 → AlreadyConsumed) · TTL 30' · invalid fail-close.
/// </summary>
public class PriorityBootstrapTests : IDisposable
{
    private static readonly Guid TenantA = Guid.NewGuid();
    private static readonly Guid Customer1 = Guid.NewGuid();
    private static readonly Guid Staff1 = Guid.NewGuid();

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;

    private sealed class TestTenantProvider : ITenantProvider
    {
        public Guid TenantId => TenantA;
        public string? CurrentUser => "test";
        public bool HasTenant => true;
        public void SetTenant(Guid tenantId) { }
    }

    public PriorityBootstrapTests()
    {
        _connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared;Foreign Keys=False");
        _connection.Open();
        var ef = new ServiceCollection().AddEntityFrameworkSqlite().BuildServiceProvider();
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(Microsoft.Extensions.Logging.Abstractions.NullLogger<>));
        services.AddSingleton<ITenantProvider>(new TestTenantProvider());
        services.AddDbContext<ShopERPDbContext>(o => o.UseInternalServiceProvider(ef).UseSqlite(_connection));
        services.AddScoped<IPriorityBootstrapService, PriorityBootstrapService>();
        _sp = services.BuildServiceProvider();
        using var scope = _sp.CreateScope();
        scope.ServiceProvider.GetRequiredService<ShopERPDbContext>().Database.EnsureCreated();
    }

    public void Dispose()
    {
        _sp.Dispose();
        _connection.Dispose();
    }

    private IPriorityBootstrapService NewSvc()
    {
        var scope = _sp.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IPriorityBootstrapService>();
    }

    [Fact(DisplayName = "PR-B T1: mint → raw token trả về; DB chỉ lưu hash, không lưu raw")]
    public async Task T1_Mint_Stores_Hash_Not_Raw()
    {
        var svc = NewSvc();
        var (raw, tokenId) = await svc.MintAsync(TenantA, Customer1, "vip-week", Staff1, default);

        raw.Should().NotBeNullOrWhiteSpace();
        raw.Should().NotContain("+").And.NotContain("/").And.NotContain("="); // base64url-safe cho URL QR

        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        var row = await db.PriorityBootstrapTokens.IgnoreQueryFilters()
            .FirstAsync(t => t.Id == tokenId);
        row.TokenHash.Should().Be(PriorityBootstrapService.ComputeHash(raw));
        row.TokenHash.Should().NotBe(raw);
        row.PlanCode.Should().Be("vip-week");
        row.CustomerId.Should().Be(Customer1);
        row.CreatedByStaffUserId.Should().Be(Staff1);
        row.ConsumedAtUtc.Should().BeNull();
        row.ExpiresAtUtc.Should().BeCloseTo(DateTime.UtcNow.Add(PriorityBootstrapService.TokenTtl), TimeSpan.FromMinutes(1));
    }

    [Fact(DisplayName = "PR-B T2: consume hợp lệ → Valid + customerId/planCode/tenantId đúng")]
    public async Task T2_Consume_Valid()
    {
        var svc = NewSvc();
        var (raw, _) = await svc.MintAsync(TenantA, Customer1, "VIP-Month", null, default);

        var outcome = await svc.ConsumeAsync(raw, default);
        outcome.Result.Should().Be(BootstrapConsumeResult.Valid);
        outcome.CustomerId.Should().Be(Customer1);
        outcome.TenantId.Should().Be(TenantA);
        outcome.PlanCode.Should().Be("vip-month"); // normalized lowercase
    }

    [Fact(DisplayName = "PR-B T3: single-use — consume lần 2 → AlreadyConsumed")]
    public async Task T3_Consume_SingleUse()
    {
        var svc = NewSvc();
        var (raw, _) = await svc.MintAsync(TenantA, Customer1, "vip-week", null, default);

        (await svc.ConsumeAsync(raw, default)).Result.Should().Be(BootstrapConsumeResult.Valid);
        var second = await svc.ConsumeAsync(raw, default);
        second.Result.Should().Be(BootstrapConsumeResult.AlreadyConsumed);
        second.CustomerId.Should().Be(Guid.Empty); // fail-close không leak identity
    }

    [Fact(DisplayName = "PR-B T4: token sai/rỗng/null → Invalid, không exception")]
    public async Task T4_Consume_Invalid()
    {
        var svc = NewSvc();
        (await svc.ConsumeAsync("wrong-token-value", default)).Result.Should().Be(BootstrapConsumeResult.Invalid);
        (await svc.ConsumeAsync(null, default)).Result.Should().Be(BootstrapConsumeResult.Invalid);
        (await svc.ConsumeAsync("", default)).Result.Should().Be(BootstrapConsumeResult.Invalid);
        (await svc.ConsumeAsync(new string('x', 200), default)).Result.Should().Be(BootstrapConsumeResult.Invalid);
    }

    [Fact(DisplayName = "PR-B T5: domain guard — token hash sai format → throw")]
    public void T5_Domain_Guard()
    {
        var act = () => PriorityBootstrapToken.Create(
            new VanAn.Shared.Domain.TenantId(TenantA), Customer1, "vip-week", "tooshort", DateTime.UtcNow.AddMinutes(30));
        act.Should().Throw<ArgumentException>();

        var act2 = () => PriorityBootstrapToken.Create(
            new VanAn.Shared.Domain.TenantId(TenantA), Guid.Empty, "vip-week", new string('a', 64), DateTime.UtcNow.AddMinutes(30));
        act2.Should().Throw<ArgumentException>();
    }

    [Fact(DisplayName = "PR-B T6: consume hai token khác nhau — độc lập, không cross-consume")]
    public async Task T6_Two_Tokens_Independent()
    {
        var svc = NewSvc();
        var (raw1, _) = await svc.MintAsync(TenantA, Customer1, "vip-week", null, default);
        var (raw2, _) = await svc.MintAsync(TenantA, Customer1, "vip-week", null, default);
        raw1.Should().NotBe(raw2);

        (await svc.ConsumeAsync(raw1, default)).Result.Should().Be(BootstrapConsumeResult.Valid);
        (await svc.ConsumeAsync(raw2, default)).Result.Should().Be(BootstrapConsumeResult.Valid);
    }
}
