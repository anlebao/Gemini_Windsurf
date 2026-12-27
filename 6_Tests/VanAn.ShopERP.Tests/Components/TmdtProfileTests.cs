using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VanAn.CoreHub.Services.Compliance;
using VanAn.ShopERP.Components.Pages.Settings;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Components;

public sealed class TmdtProfileTests : ComponentTestBase
{
    private static LegalProfileDto MakeProfile(
        string sellerType = "ca-nhan",
        string? cccd = "012345678901",
        string? businessLicenseNo = null,
        string? businessLicenseIssueDate = null,
        string? businessLicenseIssuePlace = null,
        string dossierStatus = "IntakeDone",
        string? moitPublicUrl = null) => new(
            SellerType: sellerType,
            RepresentativeName: "Nguyễn Văn A",
            RepresentativeTitle: sellerType == "doanh-nghiep" ? "Giám đốc" : null,
            Cccd: cccd,
            BusinessLicenseNo: businessLicenseNo,
            BusinessLicenseIssueDate: businessLicenseIssueDate,
            BusinessLicenseIssuePlace: businessLicenseIssuePlace,
            BankName: "Vietcombank",
            BankAccountNumber: "0123456789",
            BankAccountHolder: "NGUYEN VAN A",
            IspName: "Viettel IDC",
            LaunchDate: "15/06/2026",
            WorkingHours: "08:00 - 21:00",
            DossierStatus: dossierStatus,
            MoitPublicUrl: moitPublicUrl,
            MoitBadgeHtml: null,
            UpdatedAt: new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc));

    [Fact(DisplayName = "BCT G2 T1: Renders loaded profile, readonly Vietnamese DossierStatus and MoitPublicUrl")]
    public void RendersLoadedProfile_DossierStatusAndMoitUrl()
    {
        var mockApi = new Mock<ITmdtProfileApiClient>();
        mockApi.Setup(a => a.GetProfileAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TmdtProfileLoadResult(
                true,
                MakeProfile(
                    dossierStatus: "Confirmed",
                    moitPublicUrl: "http://online.gov.vn/Home/WebDetails/99999")));
        Services.AddSingleton(mockApi.Object);

        var cut = RenderComponent<TmdtProfile>();

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid='dossier-status']").TextContent.Should().Contain("Đã xác nhận");
            var moitLink = cut.Find("[data-testid='moit-public-url']");
            moitLink.GetAttribute("href").Should().Be("http://online.gov.vn/Home/WebDetails/99999");
            cut.Find("[data-testid='input-representative-name']").GetAttribute("value").Should().Be("Nguyễn Văn A");
            cut.Find("[data-testid='input-cccd']").GetAttribute("value").Should().Be("012345678901");
            cut.Find("[data-testid='input-launch-date']").GetAttribute("value").Should().Be("2026-06-15");
        });

        cut.FindAll("[data-testid='input-business-license-no']").Should().BeEmpty();
    }

    [Fact(DisplayName = "BCT G2 T2: Toggling SellerType radio swaps CCCD and BusinessLicense field groups")]
    public void ToggleSellerType_SwapsCccdAndBusinessLicenseFields()
    {
        var mockApi = new Mock<ITmdtProfileApiClient>();
        mockApi.Setup(a => a.GetProfileAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TmdtProfileLoadResult(true, Profile: null));
        Services.AddSingleton(mockApi.Object);

        var cut = RenderComponent<TmdtProfile>();

        cut.WaitForAssertion(() =>
        {
            cut.FindAll("[data-testid='input-cccd']").Should().HaveCount(1);
            cut.FindAll("[data-testid='input-business-license-no']").Should().BeEmpty();
            cut.FindAll("[data-testid='input-business-license-issue-date']").Should().BeEmpty();
            cut.FindAll("[data-testid='input-business-license-issue-place']").Should().BeEmpty();
        });

        cut.Find("[data-testid='seller-type-doanh-nghiep']").Change("doanh-nghiep");

        cut.WaitForAssertion(() =>
        {
            cut.FindAll("[data-testid='input-cccd']").Should().BeEmpty();
            cut.FindAll("[data-testid='input-business-license-no']").Should().HaveCount(1);
            cut.FindAll("[data-testid='input-business-license-issue-date']").Should().HaveCount(1);
            cut.FindAll("[data-testid='input-business-license-issue-place']").Should().HaveCount(1);
        });

        cut.Find("[data-testid='seller-type-ca-nhan']").Change("ca-nhan");

        cut.WaitForAssertion(() =>
        {
            cut.FindAll("[data-testid='input-cccd']").Should().HaveCount(1);
            cut.FindAll("[data-testid='input-business-license-no']").Should().BeEmpty();
        });
    }

    [Fact(DisplayName = "BCT G2 T3: Submit sends expected payload, shows success alert, and reloads DTO")]
    public void Submit_CallsApiWithPayload_ShowsSuccessAndReloadsDto()
    {
        var mockApi = new Mock<ITmdtProfileApiClient>();
        var getCalls = 0;
        SaveLegalProfileRequest? captured = null;

        mockApi.Setup(a => a.GetProfileAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                getCalls++;
                return getCalls == 1
                    ? new TmdtProfileLoadResult(true, Profile: null)
                    : new TmdtProfileLoadResult(true, MakeProfile(
                        sellerType: "doanh-nghiep",
                        cccd: null,
                        businessLicenseNo: "0101234567",
                        businessLicenseIssueDate: "10/01/2020",
                        businessLicenseIssuePlace: "Sở KHĐT Hà Nội",
                        dossierStatus: "IntakeDone"));
            });

        mockApi.Setup(a => a.SaveProfileAsync(It.IsAny<SaveLegalProfileRequest>(), It.IsAny<CancellationToken>()))
            .Callback<SaveLegalProfileRequest, CancellationToken>((req, _) => captured = req)
            .ReturnsAsync(new TmdtProfileSaveResult(true, MakeProfile(
                sellerType: "doanh-nghiep",
                cccd: null,
                businessLicenseNo: "0101234567",
                businessLicenseIssueDate: "10/01/2020",
                businessLicenseIssuePlace: "Sở KHĐT Hà Nội",
                dossierStatus: "IntakeDone")));

        Services.AddSingleton(mockApi.Object);

        var cut = RenderComponent<TmdtProfile>();

        cut.WaitForAssertion(() => cut.Find("[data-testid='seller-type-doanh-nghiep']"));
        cut.Find("[data-testid='seller-type-doanh-nghiep']").Change("doanh-nghiep");

        cut.Find("[data-testid='input-representative-name']").Input("Trần Thị B");
        cut.Find("[data-testid='input-representative-title']").Input("Giám đốc");
        cut.Find("[data-testid='input-business-license-no']").Input("0101234567");
        cut.Find("[data-testid='input-business-license-issue-date']").Input("2020-01-10");
        cut.Find("[data-testid='input-business-license-issue-place']").Input("Sở KHĐT Hà Nội");
        cut.Find("[data-testid='input-bank-name']").Input("ACB");
        cut.Find("[data-testid='input-bank-account-number']").Input("987654321");
        cut.Find("[data-testid='input-bank-account-holder']").Input("CONG TY B");
        cut.Find("[data-testid='input-isp-name']").Input("FPT Telecom");
        cut.Find("[data-testid='input-launch-date']").Input("2026-07-01");
        cut.Find("[data-testid='input-working-hours']").Input("08:00 - 17:30");

        cut.Find("form[data-testid='tmdt-profile-form']").Submit();

        cut.WaitForAssertion(() =>
        {
            captured.Should().NotBeNull();
            captured!.SellerType.Should().Be("doanh-nghiep");
            captured.RepresentativeName.Should().Be("Trần Thị B");
            captured.RepresentativeTitle.Should().Be("Giám đốc");
            captured.Cccd.Should().BeNull();
            captured.BusinessLicenseNo.Should().Be("0101234567");
            captured.BusinessLicenseIssueDate.Should().Be("10/01/2020");
            captured.BusinessLicenseIssuePlace.Should().Be("Sở KHĐT Hà Nội");
            captured.BankName.Should().Be("ACB");
            captured.BankAccountNumber.Should().Be("987654321");
            captured.BankAccountHolder.Should().Be("CONG TY B");
            captured.IspName.Should().Be("FPT Telecom");
            captured.LaunchDate.Should().Be("01/07/2026");
            captured.WorkingHours.Should().Be("08:00 - 17:30");

            cut.Find("[data-testid='alert-success']").TextContent.Should().Contain("thành công");
            getCalls.Should().Be(2);
            cut.Find("[data-testid='dossier-status']").TextContent.Should().Contain("Đã tiếp nhận");
        });
    }

    [Fact(DisplayName = "BCT G2 T4: Displays validation errors dictionary from API including TenantSettings guidance")]
    public void Submit_WhenApiReturnsValidationErrors_DisplaysAllFieldAndContactErrors()
    {
        var mockApi = new Mock<ITmdtProfileApiClient>();
        mockApi.Setup(a => a.GetProfileAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TmdtProfileLoadResult(true, Profile: null));

        mockApi.Setup(a => a.SaveProfileAsync(It.IsAny<SaveLegalProfileRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TmdtProfileSaveResult(
                Success: false,
                ErrorMessage: "Dữ liệu hồ sơ pháp lý không hợp lệ.",
                ValidationErrors: new Dictionary<string, string>
                {
                    ["cccd"] = "cccd phải gồm đúng 12 chữ số khi sellerType là ca-nhan.",
                    ["launchDate"] = "launchDate là bắt buộc.",
                    ["taxCode"] = "Mã số thuế phải là 10 số, 10 số + '-xxx', hoặc 12 số. Cập nhật trong cài đặt cửa hàng.",
                    ["contactPhone"] = "Số điện thoại Việt Nam không hợp lệ. Cập nhật trong cài đặt cửa hàng."
                }));

        Services.AddSingleton(mockApi.Object);

        var cut = RenderComponent<TmdtProfile>();

        cut.WaitForAssertion(() => cut.Find("form[data-testid='tmdt-profile-form']"));
        // Submit without filling anything — must NOT block client-side, must delegate to API
        cut.Find("form[data-testid='tmdt-profile-form']").Submit();

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid='error-cccd']").TextContent.Should().Contain("12 chữ số");
            cut.Find("[data-testid='error-launchDate']").TextContent.Should().Contain("launchDate là bắt buộc");
            var storeSettingsAlert = cut.Find("[data-testid='alert-store-settings-errors']");
            storeSettingsAlert.TextContent.Should().Contain("Mã số thuế");
            storeSettingsAlert.TextContent.Should().Contain("Cập nhật trong cài đặt cửa hàng");
            storeSettingsAlert.TextContent.Should().Contain("Số điện thoại Việt Nam không hợp lệ");
        });
    }

    [Fact(DisplayName = "BCT G2 T5: Masked CCCD from GET is preserved untouched on PUT round-trip")]
    public void MaskedCccd_RoundTripWithoutEdit_SendsMaskedValueBackToApi()
    {
        var mockApi = new Mock<ITmdtProfileApiClient>();
        SaveLegalProfileRequest? captured = null;

        mockApi.Setup(a => a.GetProfileAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TmdtProfileLoadResult(true, MakeProfile(sellerType: "ca-nhan", cccd: "********8901")));

        mockApi.Setup(a => a.SaveProfileAsync(It.IsAny<SaveLegalProfileRequest>(), It.IsAny<CancellationToken>()))
            .Callback<SaveLegalProfileRequest, CancellationToken>((req, _) => captured = req)
            .ReturnsAsync(new TmdtProfileSaveResult(true, MakeProfile(sellerType: "ca-nhan", cccd: "********8901")));

        Services.AddSingleton(mockApi.Object);

        var cut = RenderComponent<TmdtProfile>();

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid='input-cccd']").GetAttribute("value").Should().Be("********8901");
        });

        // Edit another field without touching CCCD
        cut.Find("[data-testid='input-working-hours']").Input("09:00 - 20:00");
        cut.Find("form[data-testid='tmdt-profile-form']").Submit();

        cut.WaitForAssertion(() =>
        {
            captured.Should().NotBeNull();
            captured!.Cccd.Should().Be("********8901");
            captured.WorkingHours.Should().Be("09:00 - 20:00");
        });
    }

    [Fact(DisplayName = "BCT G2 T6: Load failure hides form to prevent overwrite and allows retry")]
    public void LoadFailure_HidesFormAndAllowsRetry()
    {
        var mockApi = new Mock<ITmdtProfileApiClient>();
        var calls = 0;
        mockApi.Setup(a => a.GetProfileAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                calls++;
                return calls == 1
                    ? new TmdtProfileLoadResult(false, ErrorMessage: "Máy chủ tạm gián đoạn.")
                    : new TmdtProfileLoadResult(true, MakeProfile(sellerType: "ca-nhan", cccd: "012345678901"));
            });
        Services.AddSingleton(mockApi.Object);

        var cut = RenderComponent<TmdtProfile>();

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid='alert-load-error']").TextContent.Should().Contain("Máy chủ tạm gián đoạn.");
            cut.FindAll("form[data-testid='tmdt-profile-form']").Should().BeEmpty();
        });

        cut.Find("[data-testid='btn-retry-load']").Click();

        cut.WaitForAssertion(() =>
        {
            cut.FindAll("form[data-testid='tmdt-profile-form']").Should().HaveCount(1);
            cut.Find("[data-testid='input-representative-name']").GetAttribute("value").Should().Be("Nguyễn Văn A");
        });
    }
}
