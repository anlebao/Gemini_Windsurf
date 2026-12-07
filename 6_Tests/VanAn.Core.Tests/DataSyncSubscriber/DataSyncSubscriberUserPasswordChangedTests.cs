using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.Gateway.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using DemoUser = VanAn.Shared.Domain.Aggregates.UserAggregate.DemoUser;
using UserRole = VanAn.Shared.Domain.Aggregates.UserAggregate.UserRole;
using Xunit;
using FluentAssertions;

namespace VanAn.Tests.DataSyncSubscriberTests;

/// <summary>
/// PA-9 — central ingest of cell-originated "user.password.changed":
///   1. updates DemoUser.PasswordHash on central PG
///   2. bumps TokenVersion (revoke outstanding JWTs minted with old credentials)
///   3. republishes vanan.cloud.user.upserted so ALL cells refresh their SQLite mirror
/// EventId dedup + ACK are handled by the surrounding ProcessMessageAsync pipeline.
/// </summary>
public class DataSyncSubscriberUserPasswordChangedTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-0000000000AA");

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _rootSp;
    private readonly TestTenantProvider _tenantProvider;
    private readonly CapturingPublisher _publisher = new();

    public DataSyncSubscriberUserPasswordChangedTests()
    {
        _connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared");
        _connection.Open();

        var efServiceProvider = new ServiceCollection()
            .AddEntityFrameworkSqlite()
            .BuildServiceProvider();

        var services = new ServiceCollection();
        _tenantProvider = new TestTenantProvider();
        services.AddSingleton<ITenantProvider>(_tenantProvider);
        services.AddDbContext<VanAnDbContext>(opt =>
            opt.UseInternalServiceProvider(efServiceProvider)
               .UseSqlite(_connection));
        services.AddScoped<IVanAnDbContext>(sp => sp.GetRequiredService<VanAnDbContext>());
        services.AddSingleton<INatsEventPublisher>(_publisher);
        _rootSp = services.BuildServiceProvider();

        using var scope = _rootSp.CreateScope();
        scope.ServiceProvider.GetRequiredService<VanAnDbContext>().Database.EnsureCreated();
    }

    public void Dispose()
    {
        _rootSp.Dispose();
        _connection.Dispose();
    }

    private (IServiceScope scope, IVanAnDbContext dbContext) CreateScope()
    {
        var scope = _rootSp.CreateScope();
        return (scope, scope.ServiceProvider.GetRequiredService<IVanAnDbContext>());
    }

    private static DataSyncSubscriber CreateSubscriber()
    {
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build();
        return new DataSyncSubscriber(
            serviceProvider: null!,
            configuration: config,
            logger: new Mock<ILogger<DataSyncSubscriber>>().Object);
    }

    private static JsonElement ParseJson(string json) => JsonSerializer.Deserialize<JsonElement>(json)!;

    private async Task<DemoUser> SeedUserAsync(IVanAnDbContext db, string username, string password)
    {
        var user = new DemoUser(
            new TenantId(TenantA), username,
            BCrypt.Net.BCrypt.HashPassword(password, 12),
            "Nhân Viên A", UserRole.Staff);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    [Fact(DisplayName = "PA-9: user.password.changed → hash updated + TokenVersion bumped + upserted republished")]
    public async Task PasswordChanged_UpdatesHash_BumpsTv_Republishes()
    {
        var (scope, db) = CreateScope();
        _tenantProvider.SetTenant(TenantA);
        var user = await SeedUserAsync(db, "staff9@cell.local", "OldPass@123");
        var tvBefore = user.TokenVersion;
        var newHash = BCrypt.Net.BCrypt.HashPassword("NewPass@456", 12);

        var subscriber = CreateSubscriber();
        var json = $$"""
        {"UserId":"{{user.Id}}","TenantId":"{{TenantA}}","PasswordHash":"{{newHash}}"}
        """;

        await subscriber.SyncUserPasswordChangedAsync(ParseJson(json), db, scope.ServiceProvider, CancellationToken.None);

        var reloaded = await db.Users.IgnoreQueryFilters().FirstAsync(u => u.Id == user.Id);
        reloaded.PasswordHash.Should().Be(newHash, "central PG hash phải được thay bằng hash cell gửi lên");
        reloaded.TokenVersion.Should().Be(tvBefore + 1, "đổi mật khẩu phải revoke JWT cũ qua tv bump");

        _publisher.Published.Should().ContainSingle("republish vanan.cloud.user.upserted cho mọi cell mirror");
        var (subject, payload) = _publisher.Published[0];
        subject.Should().Be("vanan.cloud.user.upserted");
        var doc = JsonDocument.Parse(payload).RootElement;
        doc.GetProperty("UserId").GetGuid().Should().Be(user.Id);
        doc.GetProperty("PasswordHash").GetString().Should().Be(newHash);
        doc.GetProperty("Username").GetString().Should().Be("staff9@cell.local");
    }

    [Fact(DisplayName = "PA-9: user.password.changed cho user không tồn tại → skip bền vững (không throw, không republish)")]
    public async Task PasswordChanged_MissingUser_DurableSkip()
    {
        var (scope, db) = CreateScope();
        var subscriber = CreateSubscriber();
        var json = $$"""
        {"UserId":"{{Guid.NewGuid()}}","TenantId":"{{TenantA}}","PasswordHash":"hash"}
        """;

        var act = () => subscriber.SyncUserPasswordChangedAsync(ParseJson(json), db, scope.ServiceProvider, CancellationToken.None);

        await act.Should().NotThrowAsync("user lạ → skip, vẫn ACK (retry vô ích)");
        _publisher.Published.Should().BeEmpty();
    }

    private sealed class CapturingPublisher : INatsEventPublisher
    {
        public List<(string Subject, string Payload)> Published { get; } = new();
        public bool IsConnected => true;
        public Task PublishAsync(string subject, byte[] payload,
            IReadOnlyDictionary<string, string>? headers, CancellationToken cancellationToken = default)
        { Published.Add((subject, System.Text.Encoding.UTF8.GetString(payload))); return Task.CompletedTask; }
        public void Dispose() { }
    }
}
