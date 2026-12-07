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

    // PA-8 cell-stack mode: when EDGECELL_TOXIPROXY_API + EDGECELL_ACCOUNTING_CS are set,
    // the fixture targets the REAL cell compose stack (toxiproxy container on
    // vanan-cell-network → vanan-cell-postgres) instead of spinning Testcontainers.
    // EDGECELL_TOXIPROXY_UPSTREAM names the upstream as the toxiproxy container sees it
    // (default "postgres" = the compose service name on vanan-cell-network).
    private static readonly string? ExternalToxiproxyApi =
        Environment.GetEnvironmentVariable("EDGECELL_TOXIPROXY_API");
    private static readonly string? ExternalAccountingCs =
        Environment.GetEnvironmentVariable("EDGECELL_ACCOUNTING_CS");
    private static readonly string ExternalUpstream =
        Environment.GetEnvironmentVariable("EDGECELL_TOXIPROXY_UPSTREAM") ?? "postgres:5432";

    private static bool UseExternalStack =>
        !string.IsNullOrWhiteSpace(ExternalToxiproxyApi) &&
        !string.IsNullOrWhiteSpace(ExternalAccountingCs);

    private readonly INetwork _network = new NetworkBuilder()
        .WithName($"edgecell-wan-{Guid.NewGuid():N}")
        .Build();

    private readonly PostgreSqlContainer _postgres;
    private readonly IContainer _toxiproxy;
    private readonly HttpClient _toxiproxyClient = new() { Timeout = TimeSpan.FromSeconds(10) };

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
            // Diagnosed 2026-12-06: UntilPortIsAvailable health-checks run INSIDE the container
            // via grep/nc — the toxiproxy image is too minimal for those probes, so the check
            // loops forever even though the API server is listening. Wait on the startup log
            // line instead, which is emitted exactly when the HTTP server binds.
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Starting Toxiproxy HTTP server"))
            .Build();
    }

    public string AccountingConnectionString
    {
        get
        {
            if (UseExternalStack)
            {
                return ExternalAccountingCs!;
            }

            ushort port = _toxiproxy.GetMappedPublicPort(5432);
            return $"Host=127.0.0.1;Port={port};Database={PostgresDatabase};Username={PostgresUser};Password={PostgresPassword};Pooling=false;Timeout=2;Command Timeout=2";
        }
    }

    public async Task InitializeAsync()
    {
        if (UseExternalStack)
        {
            LogStep($"cell-stack mode: toxiproxy api {ExternalToxiproxyApi}");
            _toxiproxyClient.BaseAddress = new Uri(ExternalToxiproxyApi!);
            await CreateAccountingProxyWithRetryAsync(ExternalUpstream);
            LogStep("accounting migrate begin");
            await using AccountingDbContext externalContext = CreateAccountingDbContext(Guid.NewGuid());
            externalContext.Database.SetCommandTimeout(60);
            await externalContext.Database.MigrateAsync();
            LogStep("accounting migrate end — fixture ready (cell stack)");
            return;
        }

        LogStep("network create");
        await _network.CreateAsync();
        LogStep("postgres start");
        await _postgres.StartAsync();
        LogStep("toxiproxy start");
        await _toxiproxy.StartAsync();

        ushort apiPort = _toxiproxy.GetMappedPublicPort(8474);
        _toxiproxyClient.BaseAddress = new Uri($"http://127.0.0.1:{apiPort}");

        LogStep("proxy create");
        await CreateAccountingProxyWithRetryAsync($"{PostgresNetworkAlias}:5432");

        // Schema for the disposable accounting database uses the existing AccountingDbContext
        // migrations. S0 does not create or modify migrations; it only applies what production already has.
        LogStep("accounting migrate begin");
        await using AccountingDbContext context = CreateAccountingDbContext(Guid.NewGuid());
        context.Database.SetCommandTimeout(60);
        await context.Database.MigrateAsync();
        LogStep("accounting migrate end — fixture ready");
    }

    private static void LogStep(string step)
    {
        // xUnit captures Console per-test; these markers pinpoint the stuck step in hang diagnostics.
        Console.WriteLine($"[EdgeCellWanFixture {DateTime.UtcNow:HH:mm:ss.fff}] {step}");
    }

    public async Task DisposeAsync()
    {
        _toxiproxyClient.Dispose();
        if (UseExternalStack)
        {
            return;
        }

        await _toxiproxy.DisposeAsync();
        await _postgres.DisposeAsync();
        await _network.DeleteAsync();
    }

    private async Task CreateAccountingProxyWithRetryAsync(string upstream)
    {
        // Idempotent for external-mode reruns: drop a stale proxy of the same name
        // (fresh testcontainers just 404 here).
        try
        {
            using HttpResponseMessage _ = await _toxiproxyClient.DeleteAsync(
                $"/proxies/{AccountingProxyName}");
        }
        catch (HttpRequestException)
        {
        }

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
                        upstream,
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
                LogStep($"proxy create attempt {attempt} failed: {ex.GetType().Name}");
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
