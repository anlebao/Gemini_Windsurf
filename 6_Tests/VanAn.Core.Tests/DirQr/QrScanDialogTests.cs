using AngleSharp.Dom;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using VanAn.Directory.Components.Shared;
using VanAn.Directory.Services;
using VanAn.UI.Platform.Adapters;
using VanAn.UI.Platform.Core.Interfaces;
using Xunit;

namespace VanAn.Core.Tests.DirQr;

/// <summary>
/// DIR-QR (task_dir_qr_scan.md §3.4): QrScanDialog — manual fallback, external
/// confirm, lazy module load. Scanner camera path chỉ verify tới JS boundary
/// (checkCameraPermission/startQRScanner) — decode thật thuộc E2E spec.
/// </summary>
public class QrScanDialogTests : TestContext
{
    public QrScanDialogTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<ICssAdapter, BootstrapAdapter>();
        Services.AddSingleton(new DirectoryQrResolver("shopai.timlathay.com"));
        Services.AddLogging();
    }

    private static IElement FindButton(IRenderedFragment cut, string text)
        => cut.FindAll("button").First(b => b.TextContent.Contains(text, StringComparison.Ordinal));

    [Fact]
    public void Closed_RendersNothing()
    {
        var cut = RenderComponent<QrScanDialog>(p => p.Add(x => x.IsOpen, false));
        cut.Markup.Should().NotContain("Bật camera");
        cut.Markup.Should().NotContain("qr-manual-input");
    }

    [Fact]
    public void Open_ShowsCameraButton_AndManualFallback()
    {
        var cut = RenderComponent<QrScanDialog>(p => p.Add(x => x.IsOpen, true));
        cut.Markup.Should().Contain("Bật camera quét");
        cut.Find("#qr-manual-input").Should().NotBeNull();
    }

    [Fact]
    public void ManualSubmit_VanAnStoreUrl_OpensNewTab_AndCloses()
    {
        var closed = false;
        var cut = RenderComponent<QrScanDialog>(p => p
            .Add(x => x.IsOpen, true)
            .Add(x => x.OnClose, () => closed = true));

        cut.Find("#qr-manual-input").Input("/store/tra-sua-a");
        FindButton(cut, "Tra cứu").Click();

        JSInterop.Invocations.Should().Contain(i =>
            i.Identifier == "open"
            && i.Arguments.Any(a => Equals(a, "https://shopai.timlathay.com/store/tra-sua-a")));
        closed.Should().BeTrue();
    }

    [Fact]
    public void ManualSubmit_PlainText_BubblesKeyword_AndCloses()
    {
        string? captured = null;
        var closed = false;
        var cut = RenderComponent<QrScanDialog>(p => p
            .Add(x => x.IsOpen, true)
            .Add(x => x.OnClose, () => closed = true)
            .Add(x => x.OnSearchKeyword, kw => captured = kw));

        cut.Find("#qr-manual-input").Input("trà sữa gần đây");
        FindButton(cut, "Tra cứu").Click();

        captured.Should().Be("trà sữa gần đây");
        closed.Should().BeTrue();
        JSInterop.Invocations.Should().NotContain(i => i.Identifier == "open");
    }

    [Fact]
    public void ManualSubmit_JavascriptScheme_ShowsError_NeverOpens()
    {
        var cut = RenderComponent<QrScanDialog>(p => p.Add(x => x.IsOpen, true));

        cut.Find("#qr-manual-input").Input("javascript:alert(document.cookie)");
        FindButton(cut, "Tra cứu").Click();

        cut.Markup.Should().Contain("không hợp lệ");
        JSInterop.Invocations.Should().NotContain(i => i.Identifier == "open");
    }

    [Fact]
    public void ManualSubmit_ExternalUrl_ShowsConfirmCard_ThenOpensAfterConfirm()
    {
        var closed = false;
        var cut = RenderComponent<QrScanDialog>(p => p
            .Add(x => x.IsOpen, true)
            .Add(x => x.OnClose, () => closed = true));

        cut.Find("#qr-manual-input").Input("https://phishy.example.net/claim");
        FindButton(cut, "Tra cứu").Click();

        // Confirm card — chưa mở link, hiển thị rõ URL cho user kiểm tra
        cut.Markup.Should().Contain("ngoài hệ thống Vạn An");
        cut.Markup.Should().Contain("https://phishy.example.net/claim");
        JSInterop.Invocations.Should().NotContain(i => i.Identifier == "open");

        FindButton(cut, "Mở liên kết").Click();
        JSInterop.Invocations.Should().Contain(i =>
            i.Identifier == "open"
            && i.Arguments.Any(a => Equals(a, "https://phishy.example.net/claim")));
        closed.Should().BeTrue();
    }

    /// <summary>Lazy import chạy on-demand; khi chuỗi scanner fail (module null trong
    /// Loose mode — production: camera denied/unavailable) → fallback error + manual
    /// input vẫn hiển thị. Real camera-denied path thuộc E2E spec.</summary>
    [Fact]
    public async Task StartScan_LazyImportsQrLoader_OnFailure_ShowsFallbackError()
    {

        var cut = RenderComponent<QrScanDialog>(p => p.Add(x => x.IsOpen, true));
        FindButton(cut, "Bật camera quét").Click();
        // Pump bUnit dispatcher — async handler continuations chạy trên renderer context
        await cut.InvokeAsync(() => Task.Delay(100));

        // Module được import on-demand + ensure() gọi — lazy-load chain hoạt động
        JSInterop.Invocations.Should().Contain(i =>
            i.Identifier == "import"
            && i.Arguments.Any(a => Equals(a, "./js/qr-loader.js")));
        cut.Markup.Should().MatchRegex(@"Không (truy cập|khởi động) được camera");
    }

    [Fact]
    public void OnQRDetected_StorePath_StopsScanner_OpensTab_AndCloses()
    {
        var closed = false;
        var cut = RenderComponent<QrScanDialog>(p => p
            .Add(x => x.IsOpen, true)
            .Add(x => x.OnClose, () => closed = true));

        cut.InvokeAsync(() => cut.Instance.OnQRDetected("/store/quan-b"));

        JSInterop.Invocations.Should().Contain(i => i.Identifier == "stopQRScanner");
        JSInterop.Invocations.Should().Contain(i =>
            i.Identifier == "open"
            && i.Arguments.Any(a => Equals(a, "https://shopai.timlathay.com/store/quan-b")));
        closed.Should().BeTrue();
    }
}
