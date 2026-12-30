using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Commands;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.KhachLinkAggregate;
using VanAn.Shared.Domain.Aggregates.ProductCostPriceAggregate;
using VanAn.Shared.Domain.Aggregates.SystemSettingAggregate;
using Xunit;

namespace VanAn.Core.Tests.Community
{
    /// <summary>
    /// CC-RC (task cards 04/05): Reseller snapshot guards —
    /// missing ProductCostPrice detection + strict mode (card 04),
    /// OwnerTenantId fallback chain + strict mode (card 05),
    /// negative margin → FraudFlag (card 04).
    /// Calls internal SnapshotCommerceModeAsync directly (InternalsVisibleTo).
    /// </summary>
    public class ResellerSnapshotGuardTests : IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly VanAnDbContext _context;
        private readonly OrderService _service;
        private readonly Mock<IFraudFlagService> _fraudFlag = new();

        private static readonly Guid TenantGuid = Guid.NewGuid();
        private static readonly Guid ProductA = Guid.NewGuid();
        private static readonly Guid ProductB = Guid.NewGuid();
        private static readonly Guid OwnerGuid = Guid.NewGuid();
        private static readonly Guid PlatformGuid = Guid.NewGuid();

        public ResellerSnapshotGuardTests()
        {
            _connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared");
            _connection.Open();

            var efServiceProvider = new ServiceCollection().AddEntityFrameworkSqlite().BuildServiceProvider();
            var options = new DbContextOptionsBuilder<VanAnDbContext>()
                .UseInternalServiceProvider(efServiceProvider).UseSqlite(_connection)
                .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            _context = new VanAnDbContext(options);
            _context.Database.EnsureCreated();

            var commerceMode = new CommerceModeService(_context, NullLogger<CommerceModeService>.Instance);
            _service = new OrderService(
                Mock.Of<IOrderRepository>(),
                Mock.Of<IAccountingService>(),
                Mock.Of<IHKDBookRepository>(),
                Mock.Of<IAccountingEntryRepository>(),
                NullLogger<OrderService>.Instance,
                dbContext: _context,
                commerceModeService: commerceMode,
                fraudFlagService: _fraudFlag.Object);
        }

        public void Dispose()
        {
            _context.Dispose();
            _connection.Dispose();
        }

        private void SeedSetting(string key, string value)
            => _context.SystemSettings.Add(new SystemSetting(new TenantId(Guid.Empty), key, value));

        private void SeedResellerGlobal()
            => SeedSetting("GlobalCommerceMode", "Reseller");

        private static Order NewOrder(decimal total = 100_000m)
            => new(new TenantId(TenantGuid), null, total);

        private static List<OrderItemRequest> Items(params (Guid productId, int qty)[] items)
            => items.Select(i => new OrderItemRequest { ProductId = i.productId, Quantity = i.qty, TenantId = TenantGuid }).ToList();

        private void SeedCostPrice(Guid productId, decimal cost)
            => _context.ProductCostPrices.Add(new ProductCostPrice(new TenantId(TenantGuid), productId, cost));

        private async Task SaveAsync() => await _context.SaveChangesAsync();

        // ---------- Card 04: missing cost price ----------

        [Fact(DisplayName = "RC04-T1: missing cost price, strict OFF → snapshot completes, missing contributes 0")]
        public async Task MissingCost_StrictOff_PartialSnapshot()
        {
            SeedResellerGlobal();
            SeedCostPrice(ProductA, 60_000m);
            await SaveAsync();

            var order = NewOrder(200_000m);
            var items = Items((ProductA, 1), (ProductB, 2));

            await _service.SnapshotCommerceModeAsync(order, TenantGuid, items);

            Assert.Equal(CommerceMode.Reseller, order.CommerceMode);
            Assert.Equal(60_000m, order.CostPrice); // ProductB contributes 0
            Assert.Equal(140_000m, order.PlatformMargin);
        }

        [Fact(DisplayName = "RC04-T2: missing cost price, strict ON → ResellerPricingException propagates")]
        public async Task MissingCost_StrictOn_Throws()
        {
            SeedResellerGlobal();
            SeedSetting("Reseller_RequireCostPrice", "true");
            SeedCostPrice(ProductA, 60_000m);
            await SaveAsync();

            var order = NewOrder(200_000m);
            var items = Items((ProductA, 1), (ProductB, 1));

            await Assert.ThrowsAsync<ResellerPricingException>(
                () => _service.SnapshotCommerceModeAsync(order, TenantGuid, items));
        }

        [Fact(DisplayName = "RC04-T3: all cost prices present, strict ON → snapshot completes")]
        public async Task AllCostPresent_StrictOn_Ok()
        {
            SeedResellerGlobal();
            SeedSetting("Reseller_RequireCostPrice", "true");
            SeedCostPrice(ProductA, 60_000m);
            SeedCostPrice(ProductB, 30_000m);
            await SaveAsync();

            var order = NewOrder(200_000m);
            var items = Items((ProductA, 1), (ProductB, 2));

            await _service.SnapshotCommerceModeAsync(order, TenantGuid, items);

            Assert.Equal(120_000m, order.CostPrice);
            Assert.Equal(80_000m, order.PlatformMargin);
        }

        [Fact(DisplayName = "RC04-T4: negative margin → FraudFlag(Order, HighRiskScore) created")]
        public async Task NegativeMargin_CreatesFraudFlag()
        {
            SeedResellerGlobal();
            SeedCostPrice(ProductA, 150_000m); // cost > sell
            await SaveAsync();

            var order = NewOrder(100_000m);
            await _service.SnapshotCommerceModeAsync(order, TenantGuid, Items((ProductA, 1)));

            _fraudFlag.Verify(f => f.CreateFlagAsync(
                TenantGuid,
                FraudEntityType.Order,
                order.Id,
                null,
                FraudFlagType.HighRiskScore,
                It.IsAny<int>(),
                It.Is<string>(s => s.Contains("negative_margin")),
                It.IsAny<string>()), Times.Once);
        }

        [Fact(DisplayName = "RC04-T5: non-negative margin → no FraudFlag")]
        public async Task PositiveMargin_NoFraudFlag()
        {
            SeedResellerGlobal();
            SeedCostPrice(ProductA, 60_000m);
            await SaveAsync();

            var order = NewOrder(100_000m);
            await _service.SnapshotCommerceModeAsync(order, TenantGuid, Items((ProductA, 1)));

            _fraudFlag.Verify(f => f.CreateFlagAsync(
                It.IsAny<Guid>(), It.IsAny<FraudEntityType>(), It.IsAny<Guid>(),
                It.IsAny<Guid?>(), It.IsAny<FraudFlagType>(), It.IsAny<int>(),
                It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        // ---------- Card 05: OwnerTenantId fallback chain ----------

        [Fact(DisplayName = "RC05-T1: domain mapped to KLI owner → owner from domain (wins over fallback)")]
        public async Task DomainMapped_OwnerFromDomain()
        {
            SeedResellerGlobal();
            SeedSetting("Reseller_FallbackOwnerTenantId", Guid.NewGuid().ToString());
            _context.KhachLinkInstances.Add(
                new KhachLinkInstance("Shop A", KhachLinkProfile.FullCommerce, "shopa.example.com", OwnerGuid));
            await SaveAsync();

            var order = NewOrder();
            await _service.SnapshotCommerceModeAsync(order, TenantGuid, Items((ProductA, 1)), sourceDomain: "shopa.example.com");

            Assert.Equal(OwnerGuid, order.OwnerTenantId);
        }

        [Fact(DisplayName = "RC05-T2: no domain + fallback setting → owner = Reseller_FallbackOwnerTenantId")]
        public async Task NoDomain_FallbackSetting()
        {
            SeedResellerGlobal();
            SeedSetting("Reseller_FallbackOwnerTenantId", OwnerGuid.ToString());
            await SaveAsync();

            var order = NewOrder();
            await _service.SnapshotCommerceModeAsync(order, TenantGuid, Items((ProductA, 1)));

            Assert.Equal(OwnerGuid, order.OwnerTenantId);
        }

        [Fact(DisplayName = "RC05-T3: no domain + no fallback setting → owner = PlatformAccountingTenantId")]
        public async Task NoDomain_FallbackPlatform()
        {
            SeedResellerGlobal();
            SeedSetting("PlatformAccountingTenantId", PlatformGuid.ToString());
            await SaveAsync();

            var order = NewOrder();
            await _service.SnapshotCommerceModeAsync(order, TenantGuid, Items((ProductA, 1)));

            Assert.Equal(PlatformGuid, order.OwnerTenantId);
        }

        [Fact(DisplayName = "RC05-T4: unmapped domain + fallback setting → owner = fallback")]
        public async Task UnmappedDomain_FallbackSetting()
        {
            SeedResellerGlobal();
            SeedSetting("Reseller_FallbackOwnerTenantId", OwnerGuid.ToString());
            await SaveAsync();

            var order = NewOrder();
            await _service.SnapshotCommerceModeAsync(order, TenantGuid, Items((ProductA, 1)), sourceDomain: "unknown.example.com");

            Assert.Equal(OwnerGuid, order.OwnerTenantId);
        }

        [Fact(DisplayName = "RC05-T5: nothing resolvable, strict ON → ResellerPricingException")]
        public async Task NothingResolvable_StrictOn_Throws()
        {
            SeedResellerGlobal();
            SeedSetting("Reseller_RequireOwnerTenant", "true");
            await SaveAsync();

            var order = NewOrder();
            await Assert.ThrowsAsync<ResellerPricingException>(
                () => _service.SnapshotCommerceModeAsync(order, TenantGuid, Items((ProductA, 1))));
        }

        [Fact(DisplayName = "RC05-T6: nothing resolvable, strict OFF → owner null, snapshot completes (degraded)")]
        public async Task NothingResolvable_StrictOff_NullOwner()
        {
            SeedResellerGlobal();
            await SaveAsync();

            var order = NewOrder();
            await _service.SnapshotCommerceModeAsync(order, TenantGuid, Items((ProductA, 1)));

            Assert.Equal(CommerceMode.Reseller, order.CommerceMode);
            Assert.Null(order.OwnerTenantId);
        }

        [Fact(DisplayName = "RC05-T7: Marketplace mode → no Reseller checks, order stays Marketplace")]
        public async Task Marketplace_NoResellerChecks()
        {
            SeedSetting("GlobalCommerceMode", "Marketplace");
            SeedSetting("Reseller_RequireCostPrice", "true");
            await SaveAsync();

            var order = NewOrder();
            await _service.SnapshotCommerceModeAsync(order, TenantGuid, Items((ProductB, 1))); // no cost price — must not throw

            Assert.Equal(CommerceMode.Marketplace, order.CommerceMode);
        }
    }
}
