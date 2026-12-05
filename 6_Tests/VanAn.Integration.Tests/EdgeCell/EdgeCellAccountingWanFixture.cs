using System.Net.Http.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Testcontainers.PostgreSql;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.Gateway.Services;
using VanAn.Shared.Domain.Common;

namespace VanAn.Integration.Tests.EdgeCell;

/// <summary>
/// Disposable WAN harness for Edge-Cell accounting resilience tests.
/// PostgreSQL is reached only through Toxiproxy so tests can disable/enable the
/// accounting path deterministically. This fixture is test infrastructure only.
/// </summary>
public sealed class EdgeCellAccountingWanFixture : IAsyncLifetime
{
    public const string Category = "EdgeCellWanDown";
    public const string AccountingProxyName = "accounting-postgres";

    private const string PostgresNetworkAlias = "edgecell-accounting-db";
    private const string PostgresUser = "edgecell";
    private const string PostgresPassword = "edgecell";
    private const string PostgresDatabase = "edgecell_accounting";

    private readonly INetwork _network = new NetworkBuilder()
        .WithName($"edgecell-wan-{Guid.NewGuid():N}")
        .Build();

    private readonly PostgreSqlContainer _postgres;
    private readonly IContainer _toxiproxy;
    private readonly HttpClient _toxiproxyClient = new();

    static EdgeCellAccountingWanFixture()
    {
        // Production Gateway/ShopERP enable this before using Npgsql because the accounting
        // schema intentionally uses timestamp-without-time-zone columns.
        AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
    }

    public EdgeCellAccountingWanFixture()
    {
        _postgres = new PostgreSqlBuilder()
            .WithImage("postgres:16-alpine")
            .WithNetwork(_network)
            .WithNetworkAliases(PostgresNetworkAlias)
            .WithUsername(PostgresUser)
            .WithPassword(PostgresPassword)
            .WithDatabase(PostgresDatabase)
            .Build();

        _toxiproxy = new ContainerBuilder()
            .WithImage("ghcr.io/shopify/toxiproxy:2.11.0")
            .WithNetwork(_network)
            .WithPortBinding(8474, true)
            .WithPortBinding(5432, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilPortIsAvailable(8474))
            .Build();
    }

    public string AccountingConnectionString
    {
        get
        {
            ushort port = _toxiproxy.GetMappedPublicPort(5432);
            return $"Host=127.0.0.1;Port={port};Database={PostgresDatabase};Username={PostgresUser};Password={PostgresPassword};Pooling=false;Timeout=2;Command Timeout=2";
        }
    }

    public async Task InitializeAsync()
    {
        await _network.CreateAsync();
        await _postgres.StartAsync();
        await _toxiproxy.StartAsync();

        ushort apiPort = _toxiproxy.GetMappedPublicPort(8474);
        _toxiproxyClient.BaseAddress = new Uri($"http://127.0.0.1:{apiPort}");

        await CreateAccountingProxyWithRetryAsync();

        // Schema for the disposable accounting database uses the existing AccountingDbContext
        // migrations. S0 does not create or modify migrations; it only applies what production already has.
        await using AccountingDbContext context = CreateAccountingDbContext(Guid.NewGuid());
        context.Database.SetCommandTimeout(60);
        await context.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        _toxiproxyClient.Dispose();
        await _toxiproxy.DisposeAsync();
        await _postgres.DisposeAsync();
        await _network.DeleteAsync();
    }

    private async Task CreateAccountingProxyWithRetryAsync()
    {
        Exception? lastError = null;
        for (int attempt = 1; attempt <= 10; attempt++)
        {
            try
            {
                using HttpResponseMessage response = await _toxiproxyClient.PostAsJsonAsync(
                    "/proxies",
                    new
                    {
                        name = AccountingProxyName,
                        listen = "0.0.0.0:5432",
                        upstream = $"{PostgresNetworkAlias}:5432",
                        enabled = true
                    });

                if (response.IsSuccessStatusCode)
                {
                    return;
                }

                string body = await response.Content.ReadAsStringAsync();
                lastError = new InvalidOperationException(
                    $"Toxiproxy proxy creation failed with {(int)response.StatusCode}: {body}");
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                lastError = ex;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500));
        }

        throw new InvalidOperationException("Toxiproxy accounting proxy was not ready after 10 attempts", lastError);
    }

    public async Task SetAccountingReachableAsync(bool reachable, CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await _toxiproxyClient.PostAsJsonAsync(
            $"/proxies/{AccountingProxyName}",
            new { enabled = reachable },
            cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    public AccountingDbContext CreateAccountingDbContext(Guid tenantId)
    {
        DbContextOptions<AccountingDbContext> options = new DbContextOptionsBuilder<AccountingDbContext>()
            .UseNpgsql(AccountingConnectionString)
            .Options;
        return new AccountingDbContext(options, CreateTenantProvider(tenantId));
    }

    public static async Task<EdgeCellBusinessDb> CreateBusinessDbAsync(Guid tenantId)
    {
        SqliteConnection connection = new($"Data Source=edgecell_business_{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        await connection.OpenAsync();

        DbContextOptions<VanAnDbContext> options = new DbContextOptionsBuilder<VanAnDbContext>()
            .UseSqlite(connection)
            .Options;

        VanAnDbContext context = new(options, CreateTenantProvider(tenantId));
        await context.Database.EnsureCreatedAsync();
        return new EdgeCellBusinessDb(connection, context);
    }

    private static ITenantProvider CreateTenantProvider(Guid tenantId)
    {
        HttpContextTenantProvider provider = new(new HttpContextAccessor());
        provider.SetTenant(tenantId);
        return provider;
    }
}

public sealed class EdgeCellBusinessDb : IAsyncDisposable
{
    private readonly SqliteConnection _connection;

    public EdgeCellBusinessDb(SqliteConnection connection, VanAnDbContext context)
    {
        _connection = connection;
        Context = context;
        Outbox = new OutboxRepository(context, NullLogger<OutboxRepository>.Instance);
    }

    public VanAnDbContext Context { get; }
    public OutboxRepository Outbox { get; }

    public async ValueTask DisposeAsync()
    {
        await Context.DisposeAsync();
        await _connection.DisposeAsync();
    }
}
