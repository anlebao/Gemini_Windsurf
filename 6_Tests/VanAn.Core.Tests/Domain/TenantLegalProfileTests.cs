using FluentAssertions;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using VanAn.Shared.Domain.Common;
using Xunit;

namespace VanAn.Core.Tests.Domain;

public class TenantLegalProfileTests
{
    private static readonly TenantId TestTenant = new(Guid.Parse("22222222-2222-2222-2222-222222222201"));

    private static TenantLegalProfileDetails Individual() => new()
    {
        SellerType = SellerType.CaNhan,
        RepresentativeName = " Nguyễn Văn A ",
        Cccd = "001099012345",
        IspName = "Vạn An",
        LaunchDate = new DateOnly(2026, 12, 1)
    };

    private static TenantLegalProfileDetails Business() => new()
    {
        SellerType = SellerType.DoanhNghiep,
        RepresentativeName = "Trần Thị B",
        RepresentativeTitle = "Giám đốc",
        BusinessLicenseNo = "0312345678",
        BusinessLicenseIssueDate = new DateOnly(2020, 1, 15),
        BusinessLicenseIssuePlace = "Sở KHĐT TP.HCM",
        IspName = "Vạn An",
        LaunchDate = new DateOnly(2026, 12, 1)
    };

    [Fact]
    public void Constructor_SyncsIdWithProfileId_AndStartsNotStarted()
    {
        TenantLegalProfile profile = new(TestTenant, Individual());

        profile.Id.Should().NotBeEmpty().And.Be(profile.ProfileId.Value);
        profile.TenantId.Should().Be(TestTenant);
        profile.RepresentativeName.Should().Be("Nguyễn Văn A");
        profile.DossierStatus.Should().Be(DossierStatus.NotStarted);
    }

    [Fact]
    public void Constructor_EmptyTenant_Throws()
    {
        Action act = () => _ = new TenantLegalProfile(new TenantId(Guid.Empty), Individual());
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void KeepsOnlyDocumentsMatchingSellerType()
    {
        TenantLegalProfile profile = new(TestTenant, Business() with { Cccd = "001099012345" });
        profile.Cccd.Should().BeNull();
        profile.BusinessLicenseNo.Should().Be("0312345678");

        profile.UpdateDetails(Individual() with { BusinessLicenseNo = "0312345678" });
        profile.Cccd.Should().Be("001099012345");
        profile.BusinessLicenseNo.Should().BeNull();
        profile.BusinessLicenseIssueDate.Should().BeNull();
    }

    [Fact]
    public void UpdateDetails_Invalid_ThrowsWithoutMutation()
    {
        TenantLegalProfile profile = new(TestTenant, Individual());
        Action act = () => profile.UpdateDetails(Individual() with { RepresentativeName = "Khác", Cccd = "123" });

        act.Should().Throw<ArgumentException>();
        profile.RepresentativeName.Should().Be("Nguyễn Văn A");
    }

    [Fact]
    public void MarkIntakeDone_DoesNotRegressLaterStatus()
    {
        TenantLegalProfile profile = new(TestTenant, Individual());
        profile.MarkIntakeDone();
        profile.DossierStatus.Should().Be(DossierStatus.IntakeDone);

        profile.UpdateDossier(DossierStatus.Submitted, null, null);
        profile.MarkIntakeDone();
        profile.DossierStatus.Should().Be(DossierStatus.Submitted);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("/relative")]
    public void UpdateDossier_RejectsNonHttpUrl(string url)
    {
        TenantLegalProfile profile = new(TestTenant, Individual());
        Action act = () => profile.UpdateDossier(DossierStatus.Confirmed, url, null);

        act.Should().Throw<ArgumentException>();
        profile.DossierStatus.Should().Be(DossierStatus.NotStarted);
    }

    [Fact]
    public void Page_SyncsId_CanonicalizesKey_AndRejectsInvalidInput()
    {
        TenantLegalPage page = new(TestTenant, "RETURNSERVICE", "<p>x</p>", false);
        page.Id.Should().NotBeEmpty().And.Be(page.PageId.Value);
        page.Key.Should().Be("returnService");
        page.IsPublished.Should().BeFalse();

        Action badKey = () => _ = new TenantLegalPage(TestTenant, "unknown", "<p>x</p>", true);
        Action emptyHtml = () => page.Update(" ", true);
        badKey.Should().Throw<ArgumentException>();
        emptyHtml.Should().Throw<ArgumentException>();
        page.RenderedHtml.Should().Be("<p>x</p>");
    }

    [Theory]
    [InlineData("0312345678", true)]
    [InlineData("0312345678-001", true)]
    [InlineData("001099012345", true)]
    [InlineData("03123 45678", true)]
    [InlineData("031234567", false)]
    [InlineData("03123456789", false)]
    [InlineData("0312345678-01", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void TaxCode(string? value, bool valid) =>
        TenantLegalProfileValidator.IsValidTaxCode(value).Should().Be(valid);

    [Theory]
    [InlineData("0901234567", true)]
    [InlineData("+84901234567", true)]
    [InlineData("0901.234-567", true)]
    [InlineData("901234567", false)]
    [InlineData("090123", false)]
    [InlineData(null, false)]
    public void Phone(string? value, bool valid) =>
        TenantLegalProfileValidator.IsValidPhone(value).Should().Be(valid);

    [Theory]
    [InlineData("a@b.vn", true)]
    [InlineData("a@b", false)]
    [InlineData("a b@c.vn", false)]
    [InlineData(null, false)]
    public void Email(string? value, bool valid) =>
        TenantLegalProfileValidator.IsValidEmail(value).Should().Be(valid);

    [Theory]
    [InlineData("28/02/2026", true)]
    [InlineData("30/02/2026", false)]
    [InlineData("2026-02-28", false)]
    [InlineData("1/2/2026", false)]
    [InlineData(null, false)]
    public void Date(string? value, bool valid) =>
        TenantLegalProfileValidator.TryParseDate(value, out _).Should().Be(valid);

    [Fact]
    public void Details_ConditionalRequirements()
    {
        TenantLegalProfileValidator.ValidateDetails(Individual()).Should().BeEmpty();
        TenantLegalProfileValidator.ValidateDetails(Business()).Should().BeEmpty();

        TenantLegalProfileValidator.ValidateDetails(Individual() with { Cccd = "00109901234" })
            .Keys.Should().Equal("cccd");
        TenantLegalProfileValidator.ValidateDetails(Business() with
        {
            BusinessLicenseNo = null,
            BusinessLicenseIssueDate = null,
            BusinessLicenseIssuePlace = " "
        }).Keys.Should().BeEquivalentTo("businessLicenseNo", "businessLicenseIssueDate", "businessLicenseIssuePlace");
        TenantLegalProfileValidator.ValidateDetails(Individual() with { SellerType = default })
            .Keys.Should().Equal("sellerType");
    }
}
