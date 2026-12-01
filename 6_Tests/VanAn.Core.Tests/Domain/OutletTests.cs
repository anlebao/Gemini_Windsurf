using VanAn.Shared.Domain;
using Xunit;
using FluentAssertions;

namespace VanAn.Core.Tests.Domain
{
    /// <summary>
    /// TRACK A T2 (2026-12-02): Outlet entity + Order.OutletId snapshot tests.
    /// Minimal spec §16.10: Outlet = điểm bán/chi nhánh của tenant (Name/ProvinceCode/Address/IsActive);
    /// Order.OutletId nullable pass-through — null ≡ single-outlet tenant (backward compatible, no backfill).
    /// </summary>
    [Trait("Category", "Unit")]
    [Trait("Entity", "Outlet")]
    public class OutletTests
    {
        [Fact(DisplayName = "Constructor sets Name/ProvinceCode/Address, IsActive=true, TenantId")]
        public void Constructor_SetsFields()
        {
            var tenantId = Guid.NewGuid();
            var outlet = new Outlet(new TenantId(tenantId), "Chi nhánh Đà Nẵng", "48", "123 Lê Duẩn");

            outlet.Name.Should().Be("Chi nhánh Đà Nẵng");
            outlet.ProvinceCode.Should().Be("48");
            outlet.Address.Should().Be("123 Lê Duẩn");
            outlet.IsActive.Should().BeTrue();
            outlet.TenantId.Value.Should().Be(tenantId);
        }

        [Fact(DisplayName = "Constructor allows null Address (optional field)")]
        public void Constructor_NullAddress()
        {
            var outlet = new Outlet(new TenantId(Guid.NewGuid()), "Cửa hàng chính", "01", null);
            outlet.Address.Should().BeNull();
        }

        [Fact(DisplayName = "Constructor rejects empty Name")]
        public void Constructor_RejectsEmptyName()
        {
            var act = () => new Outlet(new TenantId(Guid.NewGuid()), "", "01", null);
            act.Should().Throw<ArgumentException>();
        }

        [Fact(DisplayName = "Constructor rejects empty ProvinceCode")]
        public void Constructor_RejectsEmptyProvinceCode()
        {
            var act = () => new Outlet(new TenantId(Guid.NewGuid()), "Shop", "", null);
            act.Should().Throw<ArgumentException>();
        }

        [Fact(DisplayName = "Deactivate/Activate toggle IsActive, deactivate idempotent")]
        public void DeactivateActivate_Toggles()
        {
            var outlet = new Outlet(new TenantId(Guid.NewGuid()), "Shop", "01", null);

            outlet.Deactivate();
            outlet.IsActive.Should().BeFalse();

            outlet.Deactivate(); // idempotent — không lỗi
            outlet.IsActive.Should().BeFalse();

            outlet.Activate();
            outlet.IsActive.Should().BeTrue();
        }

        [Fact(DisplayName = "Rename updates Name only")]
        public void Rename_UpdatesName()
        {
            var outlet = new Outlet(new TenantId(Guid.NewGuid()), "Old", "01", null);
            outlet.Rename("New");
            outlet.Name.Should().Be("New");
            outlet.ProvinceCode.Should().Be("01");
        }
    }

    [Trait("Category", "Unit")]
    [Trait("Entity", "Order")]
    public class OrderOutletIdTests
    {
        private static Order CreateOrder()
        {
            var tenantId = new TenantId(Guid.NewGuid());
            var items = new List<OrderItem>
            {
                OrderItem.Create(Guid.NewGuid(), tenantId, Guid.NewGuid(), Guid.NewGuid(), 1, 50000m, "Cà phê", 0.08m)
            };
            return Order.Create(Guid.NewGuid(), tenantId, null, items);
        }

        [Fact(DisplayName = "Order.OutletId defaults to null (backward compatible — no backfill)")]
        public void OutletId_DefaultsNull()
        {
            var order = CreateOrder();
            order.OutletId.Should().BeNull();
        }

        [Fact(DisplayName = "SetOutletId snapshots outlet id onto order")]
        public void SetOutletId_SetsValue()
        {
            var order = CreateOrder();
            var outletId = Guid.NewGuid();
            order.SetOutletId(outletId);
            order.OutletId.Should().Be(outletId);
        }

        [Fact(DisplayName = "SetOutletId(null) keeps null — single-outlet tenant path")]
        public void SetOutletId_Null_StaysNull()
        {
            var order = CreateOrder();
            order.SetOutletId(null);
            order.OutletId.Should().BeNull();
        }
    }
}
