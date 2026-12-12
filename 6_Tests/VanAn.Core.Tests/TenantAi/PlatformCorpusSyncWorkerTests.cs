using FluentAssertions;
using VanAn.Gateway.Services;
using Xunit;

namespace VanAn.Core.Tests.TenantAi;

/// <summary>
/// I5-P2 — PlatformCorpusSyncWorker.ContentHash: stable idempotency key cho corpus
/// ingest — cùng items (kể cả khác thứ tự) = cùng hash = server-side replay skip;
/// bất kỳ field nào đổi = hash mới = push lại.
/// </summary>
public class PlatformCorpusSyncWorkerTests
{
    private static PlatformCorpusItem Item(Guid id, string name = "Phở", decimal price = 30000m,
        string? desc = "Ngon", string? category = "Quán A")
        => new(id, name, desc, price, null, null, null, true, category);

    [Fact]
    public void ContentHash_SameItems_DifferentOrder_SameHash()
    {
        var a = Guid.NewGuid(); var b = Guid.NewGuid();
        var h1 = PlatformCorpusSyncWorker.ContentHash([Item(a, "A"), Item(b, "B")]);
        var h2 = PlatformCorpusSyncWorker.ContentHash([Item(b, "B"), Item(a, "A")]);
        h1.Should().Be(h2);
    }

    [Fact]
    public void ContentHash_FieldChanged_DifferentHash()
    {
        var id = Guid.NewGuid();
        var baseline = PlatformCorpusSyncWorker.ContentHash([Item(id)]);
        PlatformCorpusSyncWorker.ContentHash([Item(id, name: "Phở tái")]).Should().NotBe(baseline);
        PlatformCorpusSyncWorker.ContentHash([Item(id, price: 35000m)]).Should().NotBe(baseline);
        PlatformCorpusSyncWorker.ContentHash([Item(id, desc: null)]).Should().NotBe(baseline);
    }

    [Fact]
    public void ContentHash_EmptyList_StableNonEmptyHash()
    {
        var h = PlatformCorpusSyncWorker.ContentHash([]);
        h.Should().NotBeNullOrEmpty();
        h.Should().Be(PlatformCorpusSyncWorker.ContentHash([]));
    }
}
