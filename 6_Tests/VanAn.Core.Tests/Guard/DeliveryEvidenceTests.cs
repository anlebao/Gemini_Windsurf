using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.CoreHub.Tests.Guard;

/// <summary>D1 §7.1: DeliveryEvidence entity — ctor/single-identity/guards.</summary>
public class DeliveryEvidenceEntityTests
{
    private static DeliveryEvidence NewEvidence(Guid? orderId = null, string? mediaKey = "delivery-evidence/t/o/1.jpg") =>
        new(new TenantId(Guid.NewGuid()), orderId ?? Guid.NewGuid(), Guid.NewGuid(),
            DeliveryEvidenceStage.ShopHandover, DeliveryEvidenceSource.ShipperPhone,
            mediaKey!, "image/jpeg", Guid.NewGuid());

    [Fact]
    public void Constructor_Sets_Id_From_BusinessKey()
    {
        var e = NewEvidence();
        Assert.Equal(e.DeliveryEvidenceId.Value, e.Id);
        Assert.Equal("image/jpeg", e.MediaType);
        Assert.NotEqual(default, e.CapturedAt);
    }

    [Fact]
    public void Constructor_EmptyOrderId_Throws() =>
        Assert.Throws<ArgumentException>(() => NewEvidence(orderId: Guid.Empty));

    [Fact]
    public void Constructor_EmptyMediaKey_Throws() =>
        Assert.Throws<ArgumentException>(() => NewEvidence(mediaKey: ""));

    [Fact]
    public void ParkingCamera_Default_Purpose_Is_Parking()
    {
        var cam = new ParkingCamera(new TenantId(Guid.NewGuid()), "G1", "Gate", "onvif",
            CameraTransport.GatewayDirect, "http://192.168.1.10");
        Assert.Equal(CameraPurpose.Parking, cam.Purpose);
    }
}

/// <summary>D1 §7.1: repo — tenant isolation, list, dedupe.</summary>
public class DeliveryEvidenceRepositoryTests
{
    private static DeliveryEvidence NewEvidence(
        Guid tenantId, Guid orderId,
        DeliveryEvidenceStage stage = DeliveryEvidenceStage.Packing,
        string mediaKey = "delivery-evidence/t/o/1.jpg") =>
        new(new TenantId(tenantId), orderId, null, stage,
            DeliveryEvidenceSource.ShopCamera, mediaKey, "image/jpeg", Guid.NewGuid());

    [Fact]
    public async Task GetById_CrossTenant_ReturnsNull()
    {
        var scope = VanAnDbContextTestFactory.Create();
        var tenant = scope.TenantProvider!.TenantId;
        var repo = new DeliveryEvidenceRepository(scope.Context);
        var e = NewEvidence(tenant, Guid.NewGuid());
        await repo.AddAsync(e);
        await repo.SaveChangesAsync();

        Assert.Null(await repo.GetByIdAsync(e.Id, Guid.NewGuid()));
        Assert.NotNull(await repo.GetByIdAsync(e.Id, tenant));
    }

    [Fact]
    public async Task ListByOrder_Filters_Stage_And_Sorts_Desc()
    {
        var scope = VanAnDbContextTestFactory.Create();
        var tenant = scope.TenantProvider!.TenantId;
        var repo = new DeliveryEvidenceRepository(scope.Context);
        var orderId = Guid.NewGuid();
        var packing = NewEvidence(tenant, orderId, DeliveryEvidenceStage.Packing, "k/p.jpg");
        var handover = NewEvidence(tenant, orderId, DeliveryEvidenceStage.ShopHandover, "k/h.jpg");
        var otherOrder = NewEvidence(tenant, Guid.NewGuid(), DeliveryEvidenceStage.Packing, "k/x.jpg");
        await repo.AddAsync(packing);
        await repo.AddAsync(handover);
        await repo.AddAsync(otherOrder);
        await repo.SaveChangesAsync();

        var all = await repo.ListByOrderAsync(orderId, tenant);
        Assert.Equal(2, all.Count);
        Assert.Equal(handover.Id, all[0].Id); // CapturedAt desc — handover sau packing

        var onlyPacking = await repo.ListByOrderAsync(orderId, tenant, DeliveryEvidenceStage.Packing);
        Assert.Single(onlyPacking);
        Assert.Equal(DeliveryEvidenceStage.Packing, onlyPacking[0].Stage);
    }

    [Fact]
    public async Task Exists_Dedupe_By_OrderStageMediaKey()
    {
        var scope = VanAnDbContextTestFactory.Create();
        var tenant = scope.TenantProvider!.TenantId;
        var repo = new DeliveryEvidenceRepository(scope.Context);
        var orderId = Guid.NewGuid();
        await repo.AddAsync(NewEvidence(tenant, orderId, DeliveryEvidenceStage.Packing, "k/dup.jpg"));
        await repo.SaveChangesAsync();

        Assert.True(await repo.ExistsAsync(orderId, DeliveryEvidenceStage.Packing, "k/dup.jpg", tenant));
        Assert.False(await repo.ExistsAsync(orderId, DeliveryEvidenceStage.Delivered, "k/dup.jpg", tenant));
        Assert.False(await repo.ExistsAsync(orderId, DeliveryEvidenceStage.Packing, "k/other.jpg", tenant));
    }
}
