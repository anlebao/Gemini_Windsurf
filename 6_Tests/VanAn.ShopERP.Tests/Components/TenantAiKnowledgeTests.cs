using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VanAn.CoreHub.Services;
using VanAn.Shared.Services;
using VanAn.ShopERP.Components.Pages.Admin.TenantAi;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Components;

/// <summary>
/// Task AI-P10 — regression RV production: pending tab có ≥1 doc từng crash render
/// (500) vì @bind="_rejectReasons[d.Id]" đọc dictionary indexer chưa seed key.
/// </summary>
public sealed class TenantAiKnowledgeTests : ComponentTestBase
{
    private static readonly Guid Tenant = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private Mock<ITenantAiClient> RegisterClient(bool flagOn)
    {
        var client = new Mock<ITenantAiClient>(MockBehavior.Strict);
        Services.AddSingleton(client.Object);
        var flags = new Mock<IShopFeatureSettingsService>();
        flags.Setup(f => f.IsEnabledAsync(
                Tenant, TenantAiKnowledgeSyncService.FlagName, It.IsAny<CancellationToken>()))
            .ReturnsAsync(flagOn);
        Services.AddSingleton(flags.Object);
        Services.AddSingleton(new Mock<IProductService>().Object);
        Services.AddSingleton(new Mock<IBookingTenantApiClient>().Object);
        Services.AddSingleton(new Mock<IWebContentExtractor>().Object);
        Services.AddSingleton(new Mock<IMenuOcrService>().Object);
        Services.AddSingleton<IKnowledgeFileTextExtractor>(new KnowledgeFileTextExtractor());
        return client;
    }

    private Mock<ITenantAiClient> FlagOnNoDocs()
    {
        var client = RegisterClient(flagOn: true);
        client.Setup(c => c.GetDocumentsAsync(
                It.IsAny<Guid>(), "pending_review", 1, 100, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TenantAiDocList(1, 100, 0, []));
        return client;
    }

    [Fact]
    public void PendingTab_WithPendingDoc_RendersWithoutException()
    {
        var client = RegisterClient(flagOn: true);
        var doc = new TenantAiDocItem(
            Guid.NewGuid(), "faq", "E2E FAQ", "public", "pending_review",
            null, null, null, DateTime.UtcNow, false, "nội dung test");
        client.Setup(c => c.GetDocumentsAsync(Tenant, "pending_review", 1, 100, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TenantAiDocList(1, 100, 1, [doc]));

        var cut = RenderComponent<TenantAiKnowledge>();

        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='pending-doc']").Should().HaveCount(1), TimeSpan.FromSeconds(5));
        cut.Find("[data-testid='input-reject-reason']").Should().NotBeNull();
        cut.Find("[data-testid='btn-approve-doc']").Should().NotBeNull();
    }

    [Fact]
    public void FlagOff_RendersEmptyState_MakesZeroHttpCalls()
    {
        var client = RegisterClient(flagOn: false);

        var cut = RenderComponent<TenantAiKnowledge>();

        cut.Markup.Should().Contain("chưa bật");
        client.VerifyNoOtherCalls();
    }

    // ---------- AI-P12: 4 tabs theo nghiệp vụ + file upload ----------

    [Fact]
    public void FlagOn_RendersFourTabs()
    {
        FlagOnNoDocs();
        var cut = RenderComponent<TenantAiKnowledge>();

        cut.Find("[data-testid='tab-add']").Should().NotBeNull();
        cut.Find("[data-testid='tab-extract']").Should().NotBeNull();
        cut.Find("[data-testid='tab-pending']").Should().NotBeNull();
        cut.Find("[data-testid='tab-docs']").Should().NotBeNull();
    }

    [Fact]
    public void DefaultTab_IsPending_UploadFormHiddenUntilAddTab()
    {
        FlagOnNoDocs();
        var cut = RenderComponent<TenantAiKnowledge>();

        cut.FindAll("[data-testid='card-upload']").Should().BeEmpty();
        cut.FindAll("[data-testid='card-extract']").Should().BeEmpty();

        cut.Find("[data-testid='tab-add']").Click();
        cut.Find("[data-testid='card-upload']").Should().NotBeNull();
        cut.Find("[data-testid='input-doc-file']").Should().NotBeNull();
    }

    [Fact]
    public void ExtractTab_ShowsExtractCard_Only()
    {
        FlagOnNoDocs();
        var cut = RenderComponent<TenantAiKnowledge>();

        cut.Find("[data-testid='tab-extract']").Click();

        cut.Find("[data-testid='input-extract-source']").Should().NotBeNull();
        cut.FindAll("[data-testid='card-upload']").Should().BeEmpty();
        cut.FindAll("[data-testid='card-docs']").Should().BeEmpty();
    }

    [Fact]
    public void DocsTab_ShowsDocListCard_Only()
    {
        var client = FlagOnNoDocs();
        client.Setup(c => c.GetDocumentsAsync(
                It.IsAny<Guid>(), null, 1, 20, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TenantAiDocList(1, 20, 0, []));
        var cut = RenderComponent<TenantAiKnowledge>();

        cut.Find("[data-testid='tab-docs']").Click();

        cut.Find("[data-testid='card-docs']").Should().NotBeNull();
        cut.FindAll("[data-testid='card-upload']").Should().BeEmpty();
        cut.FindAll("[data-testid='card-extract']").Should().BeEmpty();
    }

    [Fact]
    public void AddTab_FileUploadTxt_FillsContentAndTitle()
    {
        FlagOnNoDocs();
        var cut = RenderComponent<TenantAiKnowledge>();
        cut.Find("[data-testid='tab-add']").Click();

        var input = cut.FindComponents<Microsoft.AspNetCore.Components.Forms.InputFile>()
            .Should().ContainSingle().Subject;
        input.UploadFiles(InputFileContent.CreateFromText("Nội dung chính sách đổi trả", "chinh-sach.txt"));

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid='input-doc-content']")
                .GetAttribute("value").Should().Be("Nội dung chính sách đổi trả");
        }, TimeSpan.FromSeconds(5));
        cut.Find("[data-testid='input-doc-title']")
            .GetAttribute("value").Should().Be("chinh-sach");
    }

    [Fact]
    public void AddTab_FileUploadUnsupportedExt_ShowsAlert()
    {
        FlagOnNoDocs();
        var cut = RenderComponent<TenantAiKnowledge>();
        cut.Find("[data-testid='tab-add']").Click();

        var input = cut.FindComponents<Microsoft.AspNetCore.Components.Forms.InputFile>().Single();
        input.UploadFiles(InputFileContent.CreateFromText("%PDF-1.4 junk", "huong-dan.pdf"));

        cut.WaitForAssertion(() =>
            cut.Markup.Should().Contain("không hỗ trợ"), TimeSpan.FromSeconds(5));
    }
}
