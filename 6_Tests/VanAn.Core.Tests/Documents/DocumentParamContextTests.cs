using Moq;
using VanAn.CoreHub.Services.Cooperative;
using VanAn.CoreHub.Services.Documents;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using Xunit;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Core.Tests.Documents;

/// <summary>
/// DOCLIB-D1 T5: DocumentParamContextService — aggregate Tenant/Settings/HtxProfile/
/// CoopTerm/DistributionConfig/ApprovedResolution thành source-key dict.
/// Tenant thường (không HtxProfile) chỉ có nhóm tenant.* + semantic labels + ngay_thang.
/// </summary>
public class DocumentParamContextTests
{
    private static DocumentParamContextService NewSvc(TestContextScope scope,
        IReadOnlyList<CoopTermDto>? terms = null,
        IReadOnlyList<DistributionResolutionDto>? resolutions = null,
        CoopDistributionConfigDto? config = null)
    {
        var gov = new Mock<ICoopGovernanceService>();
        gov.Setup(g => g.ListTermsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(terms ?? new List<CoopTermDto>());
        var res = new Mock<IDistributionResolutionService>();
        res.Setup(r => r.GetConfigAsync(It.IsAny<Guid>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(config ?? new CoopDistributionConfigDto(51m, 5m, 0.7m, 0.3m, null, false));
        res.Setup(r => r.ListAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(resolutions ?? new List<DistributionResolutionDto>());
        return new DocumentParamContextService(scope.Context, gov.Object, res.Object);
    }

    private static Tenant NewTenant(TenantId tid,
        string? address = null, string? taxCode = null, string? phone = null, string? email = null)
    {
        var settings = TenantSettings.Empty();
        if (address is not null) settings = settings.WithAddress(address);
        if (taxCode is not null) settings = settings.WithTaxCode(taxCode);
        if (phone is not null) settings = settings.WithContactPhone(phone);
        if (email is not null) settings = settings.WithContactEmail(email);
        var tenant = Tenant.CreateCompany(tid, "Công ty TNHH Test", settings);
        return tenant;
    }

    [Fact]
    public async Task Tenant_Without_HtxProfile_Gets_Only_Tenant_Keys()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var tid = new TenantId(Guid.NewGuid());
        scope.Context.Tenants.Add(NewTenant(tid,
            address: "123 Đường A", taxCode: "0123456789", phone: "0901234567", email: "a@b.c"));
        await scope.Context.SaveChangesAsync();
        var svc = NewSvc(scope);

        var ctx = await svc.BuildAsync(tid.Value);

        Assert.Equal("Công ty TNHH Test", ctx["tenant.name"]);
        Assert.Equal("123 Đường A", ctx["tenant.address"]);
        Assert.Equal("0123456789", ctx["tenant.taxCode"]);
        Assert.Equal("0901234567", ctx["tenant.phone"]);
        Assert.Equal("a@b.c", ctx["tenant.email"]);
        // Semantic labels cho mẫu BizReg
        Assert.Equal("Công ty TNHH Test", ctx["ten_doanh_nghiep"]);
        Assert.Equal("123 Đường A", ctx["tru_so"]);
        Assert.Equal("0123456789", ctx["ma_so_doanh_nghiep"]);
        Assert.Contains("ngay_thang", ctx.Keys);
        // Tenant thường → không có khối HTX
        Assert.DoesNotContain(ctx.Keys, k => k.StartsWith("htx.") || k.StartsWith("coop.")
            || k.StartsWith("distConfig.") || k.StartsWith("resolution."));
    }

    [Fact]
    public async Task HtxTenant_Gets_Full_Context()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var tid = new TenantId(Guid.NewGuid());
        var tenant = NewTenant(tid, address: "Xã Đức Nghĩa");
        scope.Context.Tenants.Add(tenant);
        var htx = HtxProfile.Create(tid, "v1", "v1");
        htx.SetCharterCapital(5_000_000_000m);
        scope.Context.HtxProfiles.Add(htx);
        await scope.Context.SaveChangesAsync();

        var terms = new List<CoopTermDto>
        {
            new(Guid.NewGuid(), "Nhiệm kỳ 2026-2030", new DateTime(2026, 1, 1), null, null, false, 3)
        };
        var resolutions = new List<DistributionResolutionDto>
        {
            new(Guid.NewGuid(), "2026-Q4", 800_000_000m, 20m, 5m, 60m, 15m,
                "NQ-01", new DateTime(2026, 12, 1), 51m, 75m, null,
                "Approved", Guid.NewGuid(), Guid.NewGuid(), new DateTime(2026, 12, 5), DateTime.UtcNow)
        };
        var svc = NewSvc(scope, terms, resolutions,
            new CoopDistributionConfigDto(55m, 6m, 0.6m, 0.4m, new DateTime(2026, 1, 1), true));

        var ctx = await svc.BuildAsync(tid.Value);

        Assert.Equal("5,000,000,000", ctx["htx.charterCapital"]);
        Assert.Equal("5,000,000,000", ctx["von_dieu_le"]);
        Assert.Equal("Nhiệm kỳ 2026-2030", ctx["coop.activeTerm"]);
        Assert.Equal("55", ctx["distConfig.patronagePoolMinPct"]);
        Assert.Equal("0.6", ctx["distConfig.usageWeight"]);
        Assert.Equal("0.4", ctx["distConfig.laborWeight"]);
        Assert.Equal("2026-Q4", ctx["resolution.period"]);
        Assert.Equal("800,000,000", ctx["resolution.totalDistributable"]);
        Assert.Equal("51", ctx["resolution.quorumPct"]);
    }

    [Fact]
    public async Task OwnerCustomer_Fills_DaiDienPhapLuat()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var tid = new TenantId(Guid.NewGuid());
        var owner = new Customer(tid, "Nguyễn Văn Chủ", "0901111222");
        var tenant = NewTenant(tid);
        tenant.AssignOwnerCustomer(owner.CustomerId.Value);
        scope.Context.Tenants.Add(tenant);
        scope.Context.Customers.Add(owner);
        await scope.Context.SaveChangesAsync();
        var svc = NewSvc(scope);

        var ctx = await svc.BuildAsync(tid.Value);

        Assert.Equal("Nguyễn Văn Chủ", ctx["dai_dien_phap_luat"]);
        Assert.Equal("Nguyễn Văn Chủ", ctx["chu_ho"]);
    }

    [Fact]
    public async Task Missing_Tenant_Returns_Only_NgayThang()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var svc = NewSvc(scope);

        var ctx = await svc.BuildAsync(Guid.NewGuid());

        Assert.Single(ctx);
        Assert.Contains("ngay_thang", ctx.Keys);
    }
}
