using FluentAssertions;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using Xunit;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR-C: Order.LinkPrioritySession — link order↔session ĐỘC LẬP fee.
/// Trước PR-C link chỉ persist khi fee áp → order không tracking được trong inbox
/// khi fee không áp (config thiếu/flag off).
/// </summary>
public class OrderPrioritySessionLinkTests
{
    private static readonly Guid TenantA = Guid.NewGuid();

    private static Order NewOrder()
    {
        Guid orderId = Guid.NewGuid();
        var item = OrderItem.Create(Guid.NewGuid(), new TenantId(TenantA), orderId,
            Guid.NewGuid(), quantity: 1, unitPrice: 50_000m, productName: "Cà phê", vatRate: 0.10m);
        return Order.Create(orderId, new TenantId(TenantA), null, [item]);
    }

    [Fact(DisplayName = "PR-C L1: link session hợp lệ → PrioritySessionId set")]
    public void L1_Link_SetsSession()
    {
        var order = NewOrder();
        var sid = Guid.NewGuid();
        order.LinkPrioritySession(sid);
        order.PrioritySessionId.Should().Be(sid);
    }

    [Fact(DisplayName = "PR-C L2: link cùng session 2 lần → no-op idempotent, không throw")]
    public void L2_LinkSame_Idempotent()
    {
        var order = NewOrder();
        var sid = Guid.NewGuid();
        order.LinkPrioritySession(sid);
        var act = () => order.LinkPrioritySession(sid);
        act.Should().NotThrow();
        order.PrioritySessionId.Should().Be(sid);
    }

    [Fact(DisplayName = "PR-C L3: link session khác khi đã link → InvalidOperationException (không ghi đè)")]
    public void L3_LinkDifferent_Throws()
    {
        var order = NewOrder();
        order.LinkPrioritySession(Guid.NewGuid());
        var act = () => order.LinkPrioritySession(Guid.NewGuid());
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact(DisplayName = "PR-C L4: link Guid.Empty → ArgumentException")]
    public void L4_LinkEmpty_Throws()
    {
        var order = NewOrder();
        var act = () => order.LinkPrioritySession(Guid.Empty);
        act.Should().Throw<ArgumentException>();
    }

    [Fact(DisplayName = "PR-C L5: link trước + ApplyPriorityServiceFee cùng session sau → cả hai cùng giá trị, không xung đột")]
    public void L5_LinkThenFee_Coexist()
    {
        var order = NewOrder();
        var sid = Guid.NewGuid();
        order.LinkPrioritySession(sid);
        // Fee path set lại cùng session — giá trị phải giữ nguyên, fee snapshot đúng.
        order.ApplyPriorityServiceFee(5_000m, configVersion: 1, sessionId: sid);
        order.PrioritySessionId.Should().Be(sid);
        order.PriorityServiceFee.Should().Be(5_000m);
    }

    [Fact(DisplayName = "PR-C L6: order mới chưa link → PrioritySessionId null (legacy path không đổi)")]
    public void L6_Unlinked_Null()
    {
        NewOrder().PrioritySessionId.Should().BeNull();
    }
}
