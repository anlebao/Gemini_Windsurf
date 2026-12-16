using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Commands;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.Core.Tests.Domain
{
    /// <summary>
    /// VS1 (venue-slots, approved 2026-12-15): Order.SlotCode first-class + VenueType terminology.
    /// Task card: docs/AI/tasks/venue_slots/task_vs1_slotcode_venuetype.md
    /// </summary>
    public class OrderSlotCodeVenueTests
    {
        private static Order CreateTestOrder()
        {
            TenantId tenantId = new(Guid.NewGuid());
            Guid orderId = Guid.NewGuid();
            OrderItem item = OrderItem.Create(Guid.NewGuid(), tenantId, orderId, Guid.NewGuid(), quantity: 1, unitPrice: 100m);
            return Order.Create(orderId, tenantId, null, [item]);
        }

        // ── T1: SetSlotCode validation ──────────────────────────────────────

        [Fact]
        public void SetSlotCode_Trims_And_Uppercases()
        {
            Order order = CreateTestOrder();
            order.SetSlotCode("  b5  ");
            Assert.Equal("B5", order.SlotCode);
        }

        [Fact]
        public void SetSlotCode_Null_Or_Empty_Sets_Null()
        {
            Order order = CreateTestOrder();
            order.SetSlotCode("B5");
            order.SetSlotCode(null);
            Assert.Null(order.SlotCode);

            order.SetSlotCode("B5");
            order.SetSlotCode("   ");
            Assert.Null(order.SlotCode);
        }

        [Fact]
        public void SetSlotCode_Over32_Throws_ArgumentException()
        {
            Order order = CreateTestOrder();
            Assert.Throws<ArgumentException>(() => order.SetSlotCode(new string('X', 33)));
        }

        [Fact]
        public void SetSlotCode_Max32_Accepted()
        {
            Order order = CreateTestOrder();
            order.SetSlotCode(new string('X', 32));
            Assert.Equal(32, order.SlotCode!.Length);
        }

        // ── T4: VenueTerminology.Get ────────────────────────────────────────

        [Theory]
        [InlineData(VenueType.Generic, "Bàn", "Bếp")]
        [InlineData(VenueType.Restaurant, "Bàn", "Bếp")]
        [InlineData(VenueType.Cafe, "Bàn", "Phòng pha chế")]
        [InlineData(VenueType.Bar, "Bàn", "Phòng pha chế")]
        [InlineData(VenueType.Karaoke, "Phòng", "Phòng pha chế")]
        [InlineData(VenueType.NailSalon, "Ghế", "Quầy làm việc")]
        [InlineData(VenueType.BarberShop, "Ghế", "Quầy làm việc")]
        public void VenueTerminology_Get_Returns_Correct_Labels(VenueType vt, string slotNoun, string prepArea)
        {
            var labels = VenueTerminology.Get(vt);
            Assert.Equal(slotNoun, labels.SlotNoun);
            Assert.Equal(prepArea, labels.PrepAreaLabel);
        }

        [Fact]
        public void VenueTerminology_Get_Unknown_Falls_Back_To_Default()
        {
            var labels = VenueTerminology.Get((VenueType)999);
            Assert.Equal("Bàn", labels.SlotNoun);
            Assert.Equal("Bếp", labels.PrepAreaLabel);
        }

        // ── T2: OrderService maps command.SlotCode → Order.SlotCode ─────────

        [Fact]
        public async Task CreateOrderFromCommandAsync_Maps_SlotCode()
        {
            var mockOrderRepository = new Mock<IOrderRepository>();
            var mockAccountingService = new Mock<IAccountingService>();
            var mockHkdBookRepository = new Mock<IHKDBookRepository>();
            var mockAccountingEntryRepository = new Mock<IAccountingEntryRepository>();
            var mockProductRepository = new Mock<IProductRepository>();
            var tenantId = new TenantId(Guid.NewGuid());

            Guid productId = Guid.NewGuid();
            Product product = new(tenantId, "Cà phê", 25.0m, "Đồ uống", 0m);
            typeof(Product).GetProperty("Id")!.SetValue(product, productId);
            typeof(Product).GetProperty("ProductId")!.SetValue(product, new ProductId(productId));
            _ = mockProductRepository
                .Setup(x => x.GetByIdAsync(new ProductId(productId), tenantId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(product);
            _ = mockOrderRepository
                .Setup(x => x.AddAsyncNoSave(It.IsAny<Order>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Order o, CancellationToken _) => o);
            _ = mockOrderRepository
                .Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(new Mock<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction>().Object);

            var service = new OrderService(
                mockOrderRepository.Object,
                mockAccountingService.Object,
                mockHkdBookRepository.Object,
                mockAccountingEntryRepository.Object,
                new NullLogger<OrderService>(),
                productRepository: mockProductRepository.Object);

            var command = new CreateOrderCommand
            {
                CustomerDeviceId = Guid.NewGuid(),
                SlotCode = "  b5 ",
                Items = [new() { ProductId = productId, Quantity = 1, UnitPrice = 25.0m }]
            };

            Order result = await service.CreateOrderFromCommandAsync(command, tenantId.Value);

            result.SlotCode.Should().Be("B5");
        }

        [Fact]
        public async Task CreateOrderFromCommandAsync_Null_SlotCode_Stays_Null()
        {
            var mockOrderRepository = new Mock<IOrderRepository>();
            var mockAccountingService = new Mock<IAccountingService>();
            var mockHkdBookRepository = new Mock<IHKDBookRepository>();
            var mockAccountingEntryRepository = new Mock<IAccountingEntryRepository>();
            var mockProductRepository = new Mock<IProductRepository>();
            var tenantId = new TenantId(Guid.NewGuid());

            Guid productId = Guid.NewGuid();
            Product product = new(tenantId, "Cà phê", 25.0m, "Đồ uống", 0m);
            typeof(Product).GetProperty("Id")!.SetValue(product, productId);
            typeof(Product).GetProperty("ProductId")!.SetValue(product, new ProductId(productId));
            _ = mockProductRepository
                .Setup(x => x.GetByIdAsync(new ProductId(productId), tenantId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(product);
            _ = mockOrderRepository
                .Setup(x => x.AddAsyncNoSave(It.IsAny<Order>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Order o, CancellationToken _) => o);
            _ = mockOrderRepository
                .Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(new Mock<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction>().Object);

            var service = new OrderService(
                mockOrderRepository.Object,
                mockAccountingService.Object,
                mockHkdBookRepository.Object,
                mockAccountingEntryRepository.Object,
                new NullLogger<OrderService>(),
                productRepository: mockProductRepository.Object);

            var command = new CreateOrderCommand
            {
                CustomerDeviceId = Guid.NewGuid(),
                Items = [new() { ProductId = productId, Quantity = 1, UnitPrice = 25.0m }]
            };

            Order result = await service.CreateOrderFromCommandAsync(command, tenantId.Value);

            result.SlotCode.Should().BeNull("anonymous/takeaway checkout không gắn chỗ ngồi");
        }

        // ── T3: Outbox payload chứa SlotCode → subscriber parse được ────────

        [Fact]
        public async Task CreateOrderFromCommandAsync_OutboxPayload_Contains_SlotCode()
        {
            var mockOrderRepository = new Mock<IOrderRepository>();
            var mockAccountingService = new Mock<IAccountingService>();
            var mockHkdBookRepository = new Mock<IHKDBookRepository>();
            var mockAccountingEntryRepository = new Mock<IAccountingEntryRepository>();
            var mockProductRepository = new Mock<IProductRepository>();
            var mockOutbox = new Mock<IOutboxRepository>();
            var tenantId = new TenantId(Guid.NewGuid());

            Guid productId = Guid.NewGuid();
            Product product = new(tenantId, "Cà phê", 25.0m, "Đồ uống", 0m);
            typeof(Product).GetProperty("Id")!.SetValue(product, productId);
            typeof(Product).GetProperty("ProductId")!.SetValue(product, new ProductId(productId));
            _ = mockProductRepository
                .Setup(x => x.GetByIdAsync(new ProductId(productId), tenantId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(product);
            _ = mockOrderRepository
                .Setup(x => x.AddAsyncNoSave(It.IsAny<Order>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Order o, CancellationToken _) => o);
            _ = mockOrderRepository
                .Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(new Mock<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction>().Object);

            OutboxEvent? captured = null;
            _ = mockOutbox
                .Setup(x => x.EnqueueAsync(It.IsAny<OutboxEvent>(), It.IsAny<CancellationToken>()))
                .Callback<OutboxEvent, CancellationToken>((e, _) => captured = e)
                .Returns(Task.CompletedTask);

            var service = new OrderService(
                mockOrderRepository.Object,
                mockAccountingService.Object,
                mockHkdBookRepository.Object,
                mockAccountingEntryRepository.Object,
                new NullLogger<OrderService>(),
                productRepository: mockProductRepository.Object,
                outboxRepository: mockOutbox.Object);

            var command = new CreateOrderCommand
            {
                CustomerDeviceId = Guid.NewGuid(),
                SlotCode = "P2",
                Items = [new() { ProductId = productId, Quantity = 1, UnitPrice = 25.0m }]
            };

            _ = await service.CreateOrderFromCommandAsync(command, tenantId.Value);

            captured.Should().NotBeNull("order created phải enqueue outbox event");
            using var doc = JsonDocument.Parse(captured!.EventData);
            doc.RootElement.GetProperty("SlotCode").GetString().Should().Be("P2");
        }
    }
}
