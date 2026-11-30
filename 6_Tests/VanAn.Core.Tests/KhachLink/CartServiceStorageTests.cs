using Bunit;
using FluentAssertions;
using System.Text.Json;
using VanAn.KhachLink.Services;
using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.Core.Tests.KhachLink;

/// <summary>
/// RV bug 2026-12-04: LoadCartFromStorageAsync chỉ restore Items + OrderNote — bỏ sót
/// OrderType/TableNumber (contract W1-1: mode sống sót qua reload → checkout fast-mode).
/// Reload trang /order hoặc /checkout mất TAKEAWAY → về classic.
/// </summary>
public class CartServiceStorageTests : TestContext
{
    [Fact(DisplayName = "Cart reload: OrderType + TableNumber được restore từ localStorage")]
    public async Task LoadCartFromStorage_Restores_OrderType_And_Table()
    {
        var stored = new CartState
        {
            Items =
            {
                new CartItem
                {
                    Id = Guid.NewGuid(), ProductId = Guid.NewGuid(), ProductName = "Cà phê sữa",
                    Description = "", Quantity = 2, UnitPrice = 25000m, TenantId = Guid.NewGuid(), TenantName = "Vạn An Cafe",
                },
            },
            OrderType = "TAKEAWAY",
            TableNumber = "7",
            OrderNote = "ít đá",
        };
        JSInterop.Setup<string>("localStorage.getItem", "vanan_cart")
            .SetResult(JsonSerializer.Serialize(stored));

        var cart = new CartService(JSInterop.JSRuntime);
        await cart.LoadCartFromStorageAsync();

        var state = cart.GetCartState();
        state.Items.Should().HaveCount(1);
        state.OrderNote.Should().Be("ít đá");
        state.OrderType.Should().Be("TAKEAWAY", "mode phải sống sót qua reload (contract W1-1)");
        state.TableNumber.Should().Be("7", "số bàn phải sống sót qua reload (contract W1-1)");
    }

    [Fact(DisplayName = "Cart reload: storage rỗng → giữ default null (backward-compatible)")]
    public async Task LoadCartFromStorage_Empty_Keeps_Defaults()
    {
        JSInterop.Setup<string>("localStorage.getItem", "vanan_cart").SetResult((string)null!);

        var cart = new CartService(JSInterop.JSRuntime);
        await cart.LoadCartFromStorageAsync();

        cart.GetCartState().OrderType.Should().BeNull();
    }
}
