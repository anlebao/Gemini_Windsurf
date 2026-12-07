using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using System.Linq;
using System.Net;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using Xunit;
using DomainTenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Core.Tests.Services
{
    /// <summary>
    /// Edge-Cell S2-9 (2026-12-06): Unit tests for CellFleetService — fleet registry
    /// CRUD + status toggle + health probe + ShopInstance binding.
    /// Uses real VanAnDbContext with SQLite in-memory (same pattern as ShopInstanceServiceTests).
    /// </summary>
    public class CellFleetServiceTests : IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly VanAnDbContext _dbContext;

        public CellFleetServiceTests()
        {
            _connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared");
            _connection.Open();
            var efServiceProvider = new ServiceCollection().AddEntityFrameworkSqlite().BuildServiceProvider();
            var options = new DbContextOptionsBuilder<VanAnDbContext>()
                .UseInternalServiceProvider(efServiceProvider).UseSqlite(_connection)
                .Options;
            _dbContext = new VanAnDbContext(options);
            _dbContext.Database.EnsureCreated();
        }

        public void Dispose()
        {
            _dbContext?.Dispose();
            _connection?.Dispose();
        }

        private CellFleetService CreateService(HttpMessageHandler? handler = null)
            => new(_dbContext,
                   new HttpClient(handler ?? new StubHandler(HttpStatusCode.OK)),
                   NullLogger<CellFleetService>.Instance);

        private sealed class StubHandler : HttpMessageHandler
        {
            private readonly HttpStatusCode _status;
            private readonly Exception? _exception;

            public StubHandler(HttpStatusCode status) => _status = status;
            public StubHandler(Exception exception) => _exception = exception;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                if (_exception is not null)
                    return Task.FromException<HttpResponseMessage>(_exception);
                return Task.FromResult(new HttpResponseMessage(_status));
            }
        }

        // ── RegisterAsync ────────────────────────────────────────────────────

        [Fact]
        public async Task RegisterAsync_Creates_Cell_With_Provisioning_Status()
        {
            var service = CreateService();
            var cell = await service.RegisterAsync("cell-vanan-01", "edge", siteId: "site-hcm-01",
                ingressRelayRoute: "api-vanan01.khachvip.online");

            Assert.NotEqual(Guid.Empty, cell.Id);
            Assert.Equal("cell-vanan-01", cell.Code);
            Assert.Equal("edge", cell.Type);
            Assert.Equal("Provisioning", cell.Status);
            Assert.Equal("site-hcm-01", cell.SiteId);
            Assert.Equal("api-vanan01.khachvip.online", cell.IngressRelayRoute);
            Assert.Equal("Unknown", cell.HealthStatus);
        }

        [Fact]
        public async Task RegisterAsync_Rejects_Duplicate_Code()
        {
            var service = CreateService();
            await service.RegisterAsync("cell-dup");
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.RegisterAsync("cell-dup"));
        }

        [Fact]
        public async Task RegisterAsync_Rejects_Invalid_Type()
        {
            var service = CreateService();
            await Assert.ThrowsAsync<ArgumentException>(() => service.RegisterAsync("cell-x", "cloud"));
        }

        // ── Queries ─────────────────────────────────────────────────────────

        [Fact]
        public async Task GetAllAsync_Returns_All_Cells()
        {
            var service = CreateService();
            await service.RegisterAsync("cell-a");
            await service.RegisterAsync("cell-b", "regional");

            var all = await service.GetAllAsync();
            Assert.Equal(2, all.Count);
            Assert.Contains(all, c => c.Code == "cell-a");
            Assert.Contains(all, c => c.Code == "cell-b");
        }

        [Fact]
        public async Task GetByCodeAsync_Finds_Cell_By_Stable_Code()
        {
            var service = CreateService();
            var created = await service.RegisterAsync("cell-lab");

            var found = await service.GetByCodeAsync("cell-lab");
            Assert.NotNull(found);
            Assert.Equal(created.Id, found!.Id);
        }

        // ── Status toggle ───────────────────────────────────────────────────

        [Fact]
        public async Task ActivateAsync_Sets_Status_Active()
        {
            var service = CreateService();
            var cell = await service.RegisterAsync("cell-t");

            Assert.True(await service.ActivateAsync(cell.Id));
            var reloaded = await service.GetByIdAsync(cell.Id);
            Assert.Equal("Active", reloaded!.Status);
        }

        [Fact]
        public async Task DecommissionAsync_Sets_Status_Decommissioned()
        {
            var service = CreateService();
            var cell = await service.RegisterAsync("cell-t");
            await service.ActivateAsync(cell.Id);

            Assert.True(await service.DecommissionAsync(cell.Id));
            var reloaded = await service.GetByIdAsync(cell.Id);
            Assert.Equal("Decommissioned", reloaded!.Status);
        }

        [Fact]
        public async Task ActivateAsync_Returns_False_When_Not_Found()
        {
            var service = CreateService();
            Assert.False(await service.ActivateAsync(Guid.NewGuid()));
            Assert.False(await service.DecommissionAsync(Guid.NewGuid()));
        }

        // ── ShopInstance binding (tenant placement semantics — PO approved) ──

        [Fact]
        public async Task GetBoundInstancesAsync_Returns_Instances_With_CellId()
        {
            var service = CreateService();
            var cell = await service.RegisterAsync("cell-lab");

            var bound = new ShopInstance("https://api-labcell.khachvip.online", "Lab Cell ShopERP");
            bound.AssignCell(cell.Id);
            var cloud = new ShopInstance("https://api-shopa.khachvip.online", "Cloud VPS-A");
            await _dbContext.ShopInstances.AddRangeAsync(bound, cloud);
            await _dbContext.SaveChangesAsync();

            var instances = await service.GetBoundInstancesAsync(cell.Id);
            Assert.Single(instances);
            Assert.Equal("Lab Cell ShopERP", instances[0].Label);
        }

        // ── Health probe (S2-2 relay wires real tunnel probe later) ──────────

        [Fact]
        public async Task CheckHealthAsync_Healthy_When_Probe_Returns_200()
        {
            var service = CreateService(new StubHandler(HttpStatusCode.OK));
            var cell = await service.RegisterAsync("cell-h", apiBaseUrl: "http://cell.local:5003");

            var result = await service.CheckHealthAsync(cell.Id);
            Assert.Equal("Healthy", result.Status);

            var reloaded = await service.GetByIdAsync(cell.Id);
            Assert.Equal("Healthy", reloaded!.HealthStatus);
            Assert.NotNull(reloaded.LastHealthCheck);
        }

        [Fact]
        public async Task CheckHealthAsync_Down_When_Probe_Unreachable()
        {
            var service = CreateService(new StubHandler(new HttpRequestException("no route")));
            var cell = await service.RegisterAsync("cell-h", apiBaseUrl: "http://cell.local:5003");

            var result = await service.CheckHealthAsync(cell.Id);
            Assert.Equal("Down", result.Status);
        }

        [Fact]
        public async Task CheckHealthAsync_Throws_When_Cell_Not_Found()
        {
            var service = CreateService();
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.CheckHealthAsync(Guid.NewGuid()));
        }

        // ── EnrollShopInstanceAsync (S2-3 — cell + ShopInstance atomic) ─────

        [Fact]
        public async Task EnrollShopInstanceAsync_Creates_Instance_Bound_To_Cell()
        {
            var service = CreateService();
            var cell = await service.RegisterAsync("cell-e1", ingressRelayRoute: "api-e1.khachvip.online");

            var instance = await service.EnrollShopInstanceAsync(cell.Id, "Cell E1 shop");

            Assert.NotEqual(Guid.Empty, instance.Id);
            Assert.Equal(cell.Id, instance.CellId);
            Assert.Equal("Cell E1 shop", instance.Label);
            Assert.Equal("https://api-e1.khachvip.online", instance.BaseUrl); // derived from IngressRelayRoute
            Assert.Equal("https://api-e1.khachvip.online/health", instance.HealthCheckUrl);
            Assert.True(instance.IsActive);
        }

        [Fact]
        public async Task EnrollShopInstanceAsync_Explicit_Urls_Override_Derived()
        {
            var service = CreateService();
            var cell = await service.RegisterAsync("cell-e2", ingressRelayRoute: "api-e2.khachvip.online");

            var instance = await service.EnrollShopInstanceAsync(
                cell.Id, "Cell E2", baseUrl: "https://custom.example.com",
                healthCheckUrl: "https://custom.example.com/healthz", maxTenants: 5);

            Assert.Equal("https://custom.example.com", instance.BaseUrl);
            Assert.Equal("https://custom.example.com/healthz", instance.HealthCheckUrl);
            Assert.Equal(5, instance.MaxTenants);
        }

        [Fact]
        public async Task EnrollShopInstanceAsync_Throws_When_Cell_Not_Found()
        {
            var service = CreateService();
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.EnrollShopInstanceAsync(Guid.NewGuid(), "x"));
        }

        [Fact]
        public async Task EnrollShopInstanceAsync_Throws_When_Cell_Already_Has_Instance()
        {
            var service = CreateService();
            var cell = await service.RegisterAsync("cell-e3", ingressRelayRoute: "api-e3.khachvip.online");
            await service.EnrollShopInstanceAsync(cell.Id, "first");

            // Invariant pilot: 1 cell = 1 ShopInstance
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.EnrollShopInstanceAsync(cell.Id, "second"));
            Assert.Contains("already", ex.Message, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public async Task EnrollShopInstanceAsync_Requires_Label()
        {
            var service = CreateService();
            var cell = await service.RegisterAsync("cell-e4");
            await Assert.ThrowsAsync<ArgumentException>(
                () => service.EnrollShopInstanceAsync(cell.Id, "  "));
        }

        [Fact]
        public async Task EnrollShopInstanceAsync_Throws_When_No_BaseUrl_And_No_RelayRoute()
        {
            var service = CreateService();
            var cell = await service.RegisterAsync("cell-e6"); // no ingressRelayRoute
            var ex = await Assert.ThrowsAsync<ArgumentException>(
                () => service.EnrollShopInstanceAsync(cell.Id, "Cell E6"));
            Assert.Contains("BaseUrl", ex.Message + ex.ParamName, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public async Task EnrollShopInstanceAsync_Visible_In_BoundInstances()
        {
            var service = CreateService();
            var cell = await service.RegisterAsync("cell-e5", ingressRelayRoute: "api-e5.khachvip.online");
            var instance = await service.EnrollShopInstanceAsync(cell.Id, "Cell E5");

            var bound = await service.GetBoundInstancesAsync(cell.Id);
            Assert.Single(bound);
            Assert.Equal(instance.Id, bound[0].Id);
        }

        // ── PA-2: zero-touch provisioning — announce → approve → claim ──

        private const string Fp = "a1b2c3d4e5f6a1b2c3d4e5f6a1b2c3d4";
        private const string Pub = "wgPubkeyBase64Example0000000000000000000000=";

        [Fact]
        public async Task AnnounceDeviceAsync_Creates_Pending_Cell()
        {
            var service = CreateService();
            var cell = await service.AnnounceDeviceAsync(Fp, Pub, "img-2026.12.1");

            Assert.NotEqual(Guid.Empty, cell.Id);
            Assert.Equal(Fp, cell.DeviceFingerprint);
            Assert.Equal(Pub, cell.DeviceWgPubkey);
            Assert.Equal("img-2026.12.1", cell.ImageVersion);
            Assert.Equal("Pending", cell.ProvisionState);
            Assert.Equal("Provisioning", cell.Status);
            Assert.StartsWith("pending-", cell.Code);
            Assert.NotNull(cell.AnnouncedAt);
        }

        [Fact]
        public async Task AnnounceDeviceAsync_Idempotent_Same_Fingerprint()
        {
            var service = CreateService();
            var first = await service.AnnounceDeviceAsync(Fp, Pub, "v1");
            var second = await service.AnnounceDeviceAsync(Fp, Pub, "v2");

            Assert.Equal(first.Id, second.Id);
            Assert.Equal("v2", second.ImageVersion); // re-announce updates metadata
            Assert.Single(await _dbContext.Cells.IgnoreQueryFilters().ToListAsync());
        }

        [Fact]
        public async Task AnnounceDeviceAsync_Rejected_Fingerprints()
        {
            var service = CreateService();
            await Assert.ThrowsAsync<ArgumentException>(() => service.AnnounceDeviceAsync("", Pub, null));
            await Assert.ThrowsAsync<ArgumentException>(() => service.AnnounceDeviceAsync("short", Pub, null));
            await Assert.ThrowsAsync<ArgumentException>(() => service.AnnounceDeviceAsync("bad chars!!!***", Pub, null));
            await Assert.ThrowsAsync<ArgumentException>(() => service.AnnounceDeviceAsync(Fp, "", null));
        }

        [Fact]
        public async Task GetProvisionStatusAsync_Unknown_Returns_Null()
        {
            var service = CreateService();
            Assert.Null(await service.GetProvisionStatusAsync("nonexistent-fp"));
        }

        [Fact]
        public async Task ApproveDeviceAsync_Pending_To_Approved_With_Bundle()
        {
            var service = CreateService();
            await service.AnnounceDeviceAsync(Fp, Pub, "v1");
            var pending = (await service.GetProvisionStatusAsync(Fp))!;

            var approved = await service.ApproveDeviceAsync(pending.Id, code: "cell-shop-01", siteId: "site-01");

            Assert.Equal("Approved", approved.ProvisionState);
            Assert.Equal("cell-shop-01", approved.Code);
            Assert.Equal("site-01", approved.SiteId);
            Assert.NotNull(approved.WgTunnelIp);
            Assert.StartsWith("10.99.0.", approved.WgTunnelIp);
            Assert.NotNull(approved.ProvisionBundle);
            // Bundle contains the fields cell-agent needs to self-configure
            Assert.Contains("cell-shop-01", approved.ProvisionBundle);
            Assert.Contains(approved.WgTunnelIp!.Split('/')[0], approved.ProvisionBundle);
            Assert.Contains("resticPassword", approved.ProvisionBundle);
            // Approve auto-enrolls the bound ShopInstance (1 cell = 1 instance)
            var bound = await service.GetBoundInstancesAsync(approved.Id);
            Assert.Single(bound);
        }

        [Fact]
        public async Task ApproveDeviceAsync_NonPending_Throws()
        {
            var service = CreateService();
            var cell = await service.RegisterAsync("cell-manual"); // registered = not pending
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.ApproveDeviceAsync(cell.Id));
        }

        [Fact]
        public async Task ApproveDeviceAsync_Allocates_Unique_WgTunnelIp()
        {
            var service = CreateService();
            var a = await service.AnnounceDeviceAsync("fp-aaaa1111", Pub, "v1");
            var b = await service.AnnounceDeviceAsync("fp-bbbb2222", Pub, "v1");

            var ca = await service.ApproveDeviceAsync(a.Id, code: "cell-a");
            var cb = await service.ApproveDeviceAsync(b.Id, code: "cell-b");

            Assert.NotEqual(ca.WgTunnelIp, cb.WgTunnelIp);
        }

        [Fact]
        public async Task ClaimProvisionBundleAsync_Returns_Once_Then_Enrolled()
        {
            var service = CreateService();
            var announced = await service.AnnounceDeviceAsync(Fp, Pub, "v1");
            await service.ApproveDeviceAsync(announced.Id, code: "cell-claim");

            var bundle = await service.ClaimProvisionBundleAsync(Fp);
            Assert.NotNull(bundle);
            Assert.Contains("cell-claim", bundle);

            var after = await service.GetProvisionStatusAsync(Fp);
            Assert.Equal("Enrolled", after!.ProvisionState);
            Assert.Null(after.ProvisionBundle); // secrets cleared after claim

            Assert.Null(await service.ClaimProvisionBundleAsync(Fp)); // second claim = nothing
        }

        [Fact]
        public async Task ClaimProvisionBundleAsync_Pending_Returns_Null()
        {
            var service = CreateService();
            await service.AnnounceDeviceAsync(Fp, Pub, "v1");
            Assert.Null(await service.ClaimProvisionBundleAsync(Fp)); // not approved yet
        }

        [Fact]
        public async Task AnnounceDeviceAsync_PendingCap_Throws()
        {
            var service = CreateService();
            for (int i = 0; i < 500; i++)
                await service.AnnounceDeviceAsync($"fp-{i:D6}", Pub, "v1");

            await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.AnnounceDeviceAsync("fp-overflow", Pub, "v1"));
        }

        // ── PA-3: hub-agent peer reconciliation feed ──

        [Fact]
        public async Task GetWgPeersAsync_Returns_Approved_And_Enrolled()
        {
            var service = CreateService();
            var a = await service.AnnounceDeviceAsync("fp-peer-aaaa", Pub, "v1");
            var b = await service.AnnounceDeviceAsync("fp-peer-bbbb", Pub, "v1");
            await service.AnnounceDeviceAsync("fp-peer-pending", Pub, "v1"); // stays pending — excluded

            var ca = await service.ApproveDeviceAsync(a.Id, code: "cell-peer-a");
            var cb = await service.ApproveDeviceAsync(b.Id, code: "cell-peer-b");
            await service.ClaimProvisionBundleAsync("fp-peer-bbbb"); // b → Enrolled

            var peers = await service.GetWgPeersAsync();

            Assert.Equal(2, peers.Count);
            Assert.Contains(peers, p => p.Pubkey == Pub && p.WgIp == ca.WgTunnelIp!.Split('/')[0]);
            Assert.Contains(peers, p => p.Pubkey == Pub && p.WgIp == cb.WgTunnelIp!.Split('/')[0]);
        }

        [Fact]
        public async Task GetWgPeersAsync_Excludes_Decommissioned()
        {
            var service = CreateService();
            var a = await service.AnnounceDeviceAsync("fp-peer-decom", Pub, "v1");
            await service.ApproveDeviceAsync(a.Id, code: "cell-decom");
            await service.DecommissionAsync(a.Id);

            Assert.Empty(await service.GetWgPeersAsync());
        }

        // ── PA-4: admin reject pending device ──

        [Fact]
        public async Task RejectDeviceAsync_Pending_To_Rejected()
        {
            var service = CreateService();
            var cell = await service.AnnounceDeviceAsync("fp-reject-01", Pub, "v1");

            var rejected = await service.RejectDeviceAsync(cell.Id);

            Assert.Equal("Rejected", rejected.ProvisionState);
        }

        [Fact]
        public async Task RejectDeviceAsync_Stays_Rejected_On_Reannounce()
        {
            var service = CreateService();
            var cell = await service.AnnounceDeviceAsync("fp-reject-02", Pub, "v1");
            await service.RejectDeviceAsync(cell.Id);

            var re = await service.AnnounceDeviceAsync("fp-reject-02", Pub, "v1");

            Assert.Equal("Rejected", re.ProvisionState);
        }

        [Fact]
        public async Task RejectDeviceAsync_Then_Approve_Throws()
        {
            var service = CreateService();
            var cell = await service.AnnounceDeviceAsync("fp-reject-03", Pub, "v1");
            await service.RejectDeviceAsync(cell.Id);

            await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.ApproveDeviceAsync(cell.Id));
        }

        [Fact]
        public async Task RejectDeviceAsync_NonPending_Throws()
        {
            var service = CreateService();
            var cell = await service.AnnounceDeviceAsync("fp-reject-04", Pub, "v1");
            await service.ApproveDeviceAsync(cell.Id);

            await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.RejectDeviceAsync(cell.Id));
        }

        // ── Tenancy visibility (admin: tenant → cell → ShopInstance) ─────────

        [Fact]
        public async Task GetBoundTenantsAsync_Returns_Tenants_With_Instance_Link()
        {
            var service = CreateService();
            var cell = await service.RegisterAsync("cell-t1", "edge");
            var other = await service.RegisterAsync("cell-t2", "edge");
            var inst = await service.EnrollShopInstanceAsync(cell.Id, "inst-A", baseUrl: "http://10.99.0.9:5000");

            var tenant1 = DomainTenant.CreateCompany(new TenantId(Guid.NewGuid()), "Quán Trà");
            tenant1.AssignCell(cell.Id);
            tenant1.AssignToShopInstance(inst.Id);
            var tenant2 = DomainTenant.CreateCompany(new TenantId(Guid.NewGuid()), "Cafe Sáng");
            tenant2.AssignCell(cell.Id);
            var stray = DomainTenant.CreateCompany(new TenantId(Guid.NewGuid()), "Sai Cell");
            stray.AssignCell(other.Id);
            _dbContext.Tenants.AddRange(tenant1, tenant2, stray);
            await _dbContext.SaveChangesAsync();

            var bound = await service.GetBoundTenantsAsync(cell.Id);

            Assert.Equal(2, bound.Count);
            var t1 = bound.Single(t => t.Name == "Quán Trà");
            Assert.Equal(inst.Id, t1.ShopInstanceId);
            var t2 = bound.Single(t => t.Name == "Cafe Sáng");
            Assert.Null(t2.ShopInstanceId);
        }

        [Fact]
        public async Task GetBoundTenantsAsync_No_Tenants_Returns_Empty()
        {
            var service = CreateService();
            var cell = await service.RegisterAsync("cell-t3", "edge");

            var bound = await service.GetBoundTenantsAsync(cell.Id);

            Assert.Empty(bound);
        }
    }
}
