using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Services.Compliance;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Gateway.Controllers;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using VanAn.Shared.Domain.Common;
using Xunit;
using TenantEntity = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Core.Tests.Compliance;

public sealed class TenantLegalComplianceServiceTests : IDisposable
{
    private const string Cccd = "001099012345";
    private readonly TestContextScope _scope = VanAnDbContextTestFactory.Create();
    private readonly TenantLegalComplianceService _service;

    public TenantLegalComplianceServiceTests() => _service = new(_scope.Context);

    public void Dispose() => _scope.Dispose();

    private static SaveLegalProfileRequest Individual() => new()
    {
        SellerType = "ca-nhan",
        RepresentativeName = "Nguyễn Văn A",
        Cccd = Cccd,
        BankName = "VCB",
        BankAccountNumber = "9876543210",
        IspName = "Vạn An",
        LaunchDate = "01/12/2026"
    };

    private static SaveLegalProfileRequest Business() => Individual() with
    {
        SellerType = "doanh-nghiep",
        Cccd = null,
        RepresentativeTitle = "Giám đốc",
        BusinessLicenseNo = "GP-556677",
        BusinessLicenseIssueDate = "15/01/2020",
        BusinessLicenseIssuePlace = "TP.HCM"
    };

    private async Task<Guid> SeedTenantAsync(string? taxCode = "0312345678", string? address = "1 Lê Lợi")
    {
        Guid id = Guid.NewGuid();
        TenantSettings settings = new TenantSettings("shop@vanan.vn", "0901234567", address);
        if (taxCode is not null)
            settings = settings.WithTaxCode(taxCode);
        _scope.Context.Tenants.Add(TenantEntity.CreateCompany(new TenantId(id), "Shop A", settings));
        await _scope.Context.SaveChangesAsync();
        return id;
    }

    [Fact]
    public async Task SaveProfile_UpsertsOnePerTenant_AndIsolatesTenants()
    {
        Guid a = await SeedTenantAsync();
        Guid b = await SeedTenantAsync();

        LegalProfileDto created = await _service.SaveProfileAsync(a, Individual(), true, null, default);
        await _service.SaveProfileAsync(a, Individual() with { RepresentativeName = "Tên Mới" }, true, null, default);
        _scope.Context.ChangeTracker.Clear();

        created.DossierStatus.Should().Be("IntakeDone");
        LegalProfileDto? loaded = await _service.GetProfileAsync(a, true, default);
        loaded!.RepresentativeName.Should().Be("Tên Mới");
        loaded.Cccd.Should().Be(Cccd);
        loaded.LaunchDate.Should().Be("01/12/2026");
        (await _scope.Context.TenantLegalProfiles.IgnoreQueryFilters().CountAsync()).Should().Be(1);
        (await _service.GetProfileAsync(b, true, default)).Should().BeNull();
    }

    [Fact]
    public async Task SaveProfile_ReportsFieldErrors_IncludingTenantSettings()
    {
        Guid id = await SeedTenantAsync(taxCode: "123", address: " ");
        Func<Task> act = () => _service.SaveProfileAsync(
            id, Individual() with { Cccd = "1", LaunchDate = "2026-12-01" }, true, null, default);

        (await act.Should().ThrowAsync<LegalValidationException>())
            .Which.Errors.Keys.Should().BeEquivalentTo("cccd", "launchDate", "taxCode", "address");
        (await _scope.Context.TenantLegalProfiles.IgnoreQueryFilters().CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task MaskedCccd_RoundTrip_KeepsStoredValue()
    {
        Guid id = await SeedTenantAsync();
        await _service.SaveProfileAsync(id, Individual(), true, null, default);

        LegalProfileDto masked = (await _service.GetProfileAsync(id, false, default))!;
        masked.Cccd.Should().Be("********2345");
        await _service.SaveProfileAsync(id, Individual() with { Cccd = masked.Cccd }, false, null, default);

        (await _service.GetProfileAsync(id, true, default))!.Cccd.Should().Be(Cccd);
    }

    [Theory]
    [InlineData(false, "0312345678")]
    [InlineData(true, "0312345678")]
    [InlineData(false, Cccd)]
    public async Task Disclosure_ReturnsFooter_WithoutSensitiveNumbers(bool business, string taxCode)
    {
        Guid id = await SeedTenantAsync(taxCode);
        await _service.SaveProfileAsync(id, business ? Business() : Individual(), true, null, default);

        LegalDisclosureDto? dto = await _service.GetDisclosureAsync(id, default);
        string json = JsonSerializer.Serialize(dto);

        dto!.LegalName.Should().Be("Shop A");
        dto.ContactPhone.Should().Be("0901234567");
        dto.TaxCode.Should().Be(taxCode == Cccd ? "********2345" : taxCode);
        json.Should().NotContain(Cccd).And.NotContain("GP-556677").And.NotContain("9876543210");
        json.Should().NotContainEquivalentOf("cccd").And.NotContainEquivalentOf("license").And.NotContainEquivalentOf("bank");
    }

    [Fact]
    public async Task Disclosure_ListsOnlyPublishedPageKeys()
    {
        Guid id = await SeedTenantAsync();
        await _service.SaveProfileAsync(id, Individual(), true, null, default);
        await _service.SavePageAsync(id, "privacy", new("<p/>", true), null, default);
        await _service.SavePageAsync(id, "terms", new("<p/>", true), null, default);
        await _service.SavePageAsync(id, "about", new("<p/>", false), null, default); // unpublished

        LegalDisclosureDto dto = (await _service.GetDisclosureAsync(id, default))!;

        dto.PageKeys.Should().BeEquivalentTo("privacy", "terms");
        dto.PageKeys.Should().NotContain("about");
    }

    [Fact]
    public async Task Disclosure_ShowsBadgeOnlyWhenConfirmed_AndHidesInactiveTenant()
    {
        Guid id = await SeedTenantAsync();
        (await _service.GetDisclosureAsync(id, default)).Should().BeNull();
        await _service.SaveProfileAsync(id, Individual(), true, null, default);

        await _service.UpdateDossierAsync(id, new("Submitted", "https://online.gov.vn/1", "<b>ok</b>"), null, default);
        (await _service.GetDisclosureAsync(id, default))!.MoitBadgeHtml.Should().BeNull();

        await _service.UpdateDossierAsync(id, new("confirmed", "https://online.gov.vn/1", "<b>ok</b>"), null, default);
        (await _service.GetDisclosureAsync(id, default))!.MoitBadgeHtml.Should().Be("<b>ok</b>");

        TenantEntity tenant = await _scope.Context.Tenants.IgnoreQueryFilters().FirstAsync(t => t.Id == new TenantId(id));
        tenant.Suspend("test");
        await _scope.Context.SaveChangesAsync();
        (await _service.GetDisclosureAsync(id, default)).Should().BeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("5")]
    [InlineData("Unknown")]
    public async Task UpdateDossier_RejectsInvalidStatus(string? status)
    {
        Guid id = await SeedTenantAsync();
        await _service.SaveProfileAsync(id, Individual(), true, null, default);
        Func<Task> act = () => _service.UpdateDossierAsync(id, new(status, null, null), null, default);
        await act.Should().ThrowAsync<LegalValidationException>();
    }

    [Fact]
    public async Task Pages_UpsertByKey_AndExposeOnlyPublished()
    {
        Guid id = await SeedTenantAsync();
        await _service.SavePageAsync(id, "privacy", new("<p>v1</p>", false), null, default);
        (await _service.GetPublishedPageHtmlAsync(id, "privacy", default)).Should().BeNull();

        await _service.SavePageAsync(id, "PRIVACY", new("<p>v2</p>", true), null, default);
        (await _service.GetPublishedPageHtmlAsync(id, "privacy", default)).Should().Be("<p>v2</p>");

        // Canonical 12 keys: conditions (trang bắt buộc hồ sơ BCT) phải được chấp nhận.
        await _service.SavePageAsync(id, "conditions", new("<p>dk</p>", true), null, default);
        (await _service.GetPublishedPageHtmlAsync(id, "conditions", default)).Should().Be("<p>dk</p>");
        (await _scope.Context.TenantLegalPages.IgnoreQueryFilters().CountAsync()).Should().Be(2);

        Func<Task> badKey = () => _service.SavePageAsync(id, "nope", new("<p/>", true), null, default);
        await badKey.Should().ThrowAsync<LegalValidationException>();
        Func<Task> noTenant = () => _service.SavePageAsync(Guid.NewGuid(), "terms", new("<p/>", true), null, default);
        await noTenant.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task Database_EnforcesUniqueTenantAndKey()
    {
        TenantId id = new(await SeedTenantAsync());
        _scope.Context.TenantLegalPages.AddRange(
            new TenantLegalPage(id, "terms", "<p/>", true), new TenantLegalPage(id, "terms", "<p/>", true));
        Func<Task> act = () => _scope.Context.SaveChangesAsync();
        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [Theory]
    [InlineData("Owner", Cccd)]
    [InlineData("Staff", "********2345")]
    public async Task TenantController_UsesTenantContext_AndMasksCccdForNonOwner(string role, string expected)
    {
        Guid id = await SeedTenantAsync();
        await _service.SaveProfileAsync(id, Individual(), true, null, default);
        TestTenantProvider provider = new();
        provider.SetTenant(id);
        TenantLegalProfileController controller = new(_service, provider)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, role)], "test"))
                }
            }
        };

        ActionResult<LegalProfileDto> result = await controller.Get(default);
        result.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeOfType<LegalProfileDto>()
            .Which.Cccd.Should().Be(expected);
    }

    [Fact]
    public void Controllers_DeclareExpectedAuthorization()
    {
        AuthorizeAttribute tenantAuth = typeof(TenantLegalProfileController).GetCustomAttribute<AuthorizeAttribute>()!;
        tenantAuth.Policy.Should().Be("RequireTenantAccess");
        tenantAuth.Roles.Should().Be("Owner", "hồ sơ pháp lý là trách nhiệm chủ shop — nhân viên không xem/sửa");
        typeof(TenantLegalAdminController).GetCustomAttribute<AuthorizeAttribute>()!.Policy.Should().Be("SystemAdmin");
        foreach (string action in new[] { nameof(StoreLegalController.GetDisclosure), nameof(StoreLegalController.GetPage) })
            typeof(StoreLegalController).GetMethod(action)!.GetCustomAttribute<AllowAnonymousAttribute>().Should().NotBeNull();
    }
}
