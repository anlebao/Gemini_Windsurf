using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VanAn.CoreHub.Infrastructure;
using VanAn.Gateway.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using Xunit;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Core.Tests.Interaction
{
    /// <summary>
    /// Interaction Ecosystem I4.5 — intent routing (task_i4_5_intent_routing):
    /// deterministic ConversationIntentClassifier + cross-tenant offering search
    /// + booking capability flags. Classifier là pure static; service tests chạy
    /// SQLite in-memory (provider switch → normalized contains, không ILIKE).
    /// </summary>
    [Trait("Category", "Unit")]
    public class IntentRoutingI45Tests
    {
        // ── ConversationIntentClassifier (pure static) ───────────────────

        [Theory]
        [InlineData("tôi muốn đặt lịch massage")]
        [InlineData("đặt bàn tối nay 4 người")]
        [InlineData("tiệm cắt tóc gần đây")]
        [InlineData("spa gội đầu")]
        [InlineData("sửa chữa máy lạnh")]
        [InlineData("dat lich kham benh")]   // không dấu
        [InlineData("CẮT TÓC nam")]          // case-insensitive
        public void Classify_BookingSignal_ReturnsBooking(string q)
            => Assert.Equal(ConversationIntent.Booking, ConversationIntentClassifier.Classify(q));

        [Theory]
        [InlineData("mua trà sữa")]
        [InlineData("đặt đồ ăn giao tận nơi")]
        [InlineData("tiệm bánh gần đây")]
        [InlineData("quán cà phê")]
        [InlineData("mua thuốc")]
        public void Classify_OrderSignal_ReturnsOrder(string q)
            => Assert.Equal(ConversationIntent.Order, ConversationIntentClassifier.Classify(q));

        [Theory]
        [InlineData("cửa hàng gần đây")]                 // no signal
        [InlineData("đặt lịch mua hoa tươi")]            // booking + order mixed
        [InlineData("khám phá khu vực")]                 // "kham"⊂"khám phá" KHÔNG được match
        [InlineData("khen ngợi")]                        // "hen"⊂"khen" KHÔNG được match (word boundary)
        [InlineData(null)]
        [InlineData("   ")]
        public void Classify_NoOrMixedSignal_ReturnsAmbiguous(string? q)
            => Assert.Equal(ConversationIntent.Ambiguous, ConversationIntentClassifier.Classify(q));

        // ── SQLite harness ────────────────────────────────────────────────

        private static (VanAnDbContext Ctx, SqliteConnection Conn) NewDb()
        {
            var conn = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared");
            conn.Open();
            var efProvider = new ServiceCollection().AddEntityFrameworkSqlite().BuildServiceProvider();
            var options = new DbContextOptionsBuilder<VanAnDbContext>()
                .UseInternalServiceProvider(efProvider).UseSqlite(conn)
                .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            var ctx = new VanAnDbContext(options);
            ctx.Database.EnsureCreated();
            return (ctx, conn);
        }

        private static async Task<Guid> SeedTenantAsync(VanAnDbContext ctx, string name)
        {
            var id = Guid.NewGuid();
            ctx.Tenants.Add(Tenant.CreateCompany(new TenantId(id), name));
            await ctx.SaveChangesAsync();
            return id;
        }

        private static async Task SeedBookingEnabledAsync(VanAnDbContext ctx, Guid tenantId)
        {
            var cfg = new BookingTenantConfig(new TenantId(tenantId));
            cfg.Enable();
            ctx.BookingTenantConfigs.Add(cfg);
            await ctx.SaveChangesAsync();
        }

        private static AppointmentOffering NewOffering(Guid tenantId, string name, decimal price = 150_000)
            => new(new TenantId(tenantId), name, OfferingType.Service, 60, price);

        // ── GetBookingCapabilityMapAsync ──────────────────────────────────

        [Fact]
        public async Task CapabilityMap_ReflectsConfigAndOfferings()
        {
            var (ctx, conn) = NewDb();
            await using var _ = conn;
            var both = await SeedTenantAsync(ctx, "Spa A");
            var configOnly = await SeedTenantAsync(ctx, "Shop B");
            var none = await SeedTenantAsync(ctx, "Shop C");
            await SeedBookingEnabledAsync(ctx, both);
            await SeedBookingEnabledAsync(ctx, configOnly);
            ctx.AppointmentOfferings.Add(NewOffering(both, "Massage trị liệu"));
            await ctx.SaveChangesAsync();

            var svc = new TenantSearchService(ctx);
            var map = await svc.GetBookingCapabilityMapAsync([both, configOnly, none]);

            Assert.True(map[both].HasBooking);
            Assert.True(map[both].HasOfferings);
            Assert.True(map[configOnly].HasBooking);
            Assert.False(map[configOnly].HasOfferings);
            Assert.False(map[none].HasBooking);
            Assert.False(map[none].HasOfferings);
        }

        // ── SearchOfferingsAsync ──────────────────────────────────────────

        [Fact]
        public async Task SearchOfferings_BookingEnabledTenant_ReturnsHit()
        {
            var (ctx, conn) = NewDb();
            await using var _ = conn;
            var t = await SeedTenantAsync(ctx, "Thẩm mỹ An");
            await SeedBookingEnabledAsync(ctx, t);
            ctx.AppointmentOfferings.Add(NewOffering(t, "Massage Thụy Điển", 250_000));
            await ctx.SaveChangesAsync();

            var svc = new TenantSearchService(ctx);
            var hits = await svc.SearchOfferingsAsync("massage");

            var hit = Assert.Single(hits);
            Assert.Equal(t, hit.TenantId);
            Assert.Equal("Thẩm mỹ An", hit.TenantName);
            Assert.Equal("Massage Thụy Điển", hit.DisplayName);
            Assert.Equal(250_000m, hit.Price);
        }

        [Fact]
        public async Task SearchOfferings_TenantBookingDisabled_Excluded()
        {
            var (ctx, conn) = NewDb();
            await using var _ = conn;
            var t = await SeedTenantAsync(ctx, "Spa Chưa Bật");
            // KHÔNG seed BookingTenantConfig — tenant có offering nhưng chưa bật booking
            ctx.AppointmentOfferings.Add(NewOffering(t, "Massage đá nóng"));
            await ctx.SaveChangesAsync();

            var svc = new TenantSearchService(ctx);
            Assert.Empty(await svc.SearchOfferingsAsync("massage"));
        }

        [Fact]
        public async Task SearchOfferings_NeedsReviewAndInactive_Excluded()
        {
            var (ctx, conn) = NewDb();
            await using var _ = conn;
            var t = await SeedTenantAsync(ctx, "Spa X");
            await SeedBookingEnabledAsync(ctx, t);
            var needsReview = NewOffering(t, "Massage chưa duyệt");
            needsReview.MarkNeedsReview();
            var inactive = NewOffering(t, "Massage ngừng bán");
            inactive.Deactivate();
            ctx.AppointmentOfferings.AddRange(needsReview, inactive);
            await ctx.SaveChangesAsync();

            var svc = new TenantSearchService(ctx);
            Assert.Empty(await svc.SearchOfferingsAsync("massage"));
        }

        [Fact]
        public async Task SearchOfferings_NormalizedMatch_VietnameseNoDiacritics()
        {
            var (ctx, conn) = NewDb();
            await using var _ = conn;
            var t = await SeedTenantAsync(ctx, "Tiệm Tóc Đẹp");
            await SeedBookingEnabledAsync(ctx, t);
            ctx.AppointmentOfferings.Add(NewOffering(t, "Cắt tóc nam tạo kiểu"));
            await ctx.SaveChangesAsync();

            var svc = new TenantSearchService(ctx);
            Assert.Single(await svc.SearchOfferingsAsync("cat toc"));
        }

        [Fact]
        public async Task SearchOfferings_EmptyQuery_ReturnsEmpty()
        {
            var (ctx, conn) = NewDb();
            await using var _ = conn;
            var svc = new TenantSearchService(ctx);
            Assert.Empty(await svc.SearchOfferingsAsync("  "));
            Assert.Empty(await svc.SearchOfferingsAsync(null));
        }

        // ── Store DTO flags ───────────────────────────────────────────────

        [Fact]
        public async Task StoreInfoMap_CarriesBookingFlags()
        {
            var (ctx, conn) = NewDb();
            await using var _ = conn;
            var t = await SeedTenantAsync(ctx, "Hybrid Shop");
            await SeedBookingEnabledAsync(ctx, t);
            ctx.AppointmentOfferings.Add(NewOffering(t, "Dịch vụ A"));
            await ctx.SaveChangesAsync();

            var svc = new TenantSearchService(ctx);
            var map = await svc.GetStoreInfoMapAsync([t]);

            Assert.True(map[t].HasBooking);
            Assert.True(map[t].HasOfferings);
        }
    }
}
