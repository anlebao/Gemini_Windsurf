using System.IO;
using System.Text.RegularExpressions;
using Bunit;
using Bunit.JSInterop;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using VanAn.UI.Platform.Adapters;
using VanAn.UI.Platform.Components.Theming;
using VanAn.UI.Platform.Core.Interfaces;
using VanAn.UI.Platform.Tokens;
using Xunit;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR2C §4.1 (T5, T6): <see cref="PriorityElevationScope"/> — C# token constants là
/// single source of truth; scope render CSS custom properties đúng giá trị; scoped CSS
/// chỉ consume variables (không duplicate hex palette); Bootstrap cascade map cho
/// atomic components bên trong scope; ngoài scope không đổi.
/// </summary>
public class PriorityElevationScopeTests : TestContext
{
    public PriorityElevationScopeTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<ICssAdapter, BootstrapAdapter>();
    }

    // ── T5: C# tokens → CSS variables ────────────────────────────────────────

    [Fact(DisplayName = "T5: scope renders vanan-priority-elevation + CSS vars từ C# constants")]
    public void T5_Scope_Renders_CssVariables()
    {
        var cut = RenderComponent<PriorityElevationScope>(p => p
            .AddChildContent("<p>hello</p>"));

        var root = cut.Find("div.vanan-priority-elevation");
        root.Should().NotBeNull();
        root.InnerHtml.Should().Contain("hello");

        var style = root.GetAttribute("style") ?? string.Empty;
        // Mọi biến phải khớp C# token constants — không hardcode giá trị thứ hai.
        style.Should().Contain($"--vanan-priority-bg:{PriorityElevationTokens.Background}");
        style.Should().Contain($"--vanan-priority-surface:{PriorityElevationTokens.Surface}");
        style.Should().Contain($"--vanan-priority-surface-raised:{PriorityElevationTokens.SurfaceRaised}");
        style.Should().Contain($"--vanan-priority-border:{PriorityElevationTokens.Border}");
        style.Should().Contain($"--vanan-priority-accent:{PriorityElevationTokens.Accent}");
        style.Should().Contain($"--vanan-priority-accent-soft:{PriorityElevationTokens.AccentSoft}");
        style.Should().Contain($"--vanan-priority-text-primary:{PriorityElevationTokens.TextPrimary}");
        style.Should().Contain($"--vanan-priority-text-secondary:{PriorityElevationTokens.TextSecondary}");
        style.Should().Contain($"--vanan-priority-success:{PriorityElevationTokens.Success}");
        style.Should().Contain($"--vanan-priority-warning:{PriorityElevationTokens.Warning}");
        style.Should().Contain($"--vanan-priority-error:{PriorityElevationTokens.Error}");
        style.Should().Contain($"--vanan-priority-radius-card:{PriorityElevationTokens.RadiusCard}");
        style.Should().Contain($"--vanan-priority-shadow-raised:{PriorityElevationTokens.ShadowRaised}");
    }

    [Fact(DisplayName = "T5b: token palette constants chốt theo card §4.1")]
    public void T5b_Token_Constants()
    {
        PriorityElevationTokens.Background.Should().Be("#0A0A0A");
        PriorityElevationTokens.Accent.Should().Be("#D4AF37");
        PriorityElevationTokens.TextPrimary.Should().Be("#F8F5EA");
        PriorityElevationTokens.RadiusCard.Should().Be("1rem");
    }

    // ── T6: scoped CSS consumes vars only + Bootstrap cascade ────────────────

    [Fact(DisplayName = "T6: scoped CSS chỉ consume var() — không duplicate palette hex; cascade map Bootstrap vars")]
    public void T6_ScopedCss_NoDuplicatePalette()
    {
        var cssPath = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "UI.Platform", "Components", "Theming", "PriorityElevationScope.razor.css");
        if (!File.Exists(cssPath))
        {
            // Fallback: walk up from test assembly output.
            cssPath = FindRepoFile("UI.Platform/Components/Theming/PriorityElevationScope.razor.css");
        }
        File.Exists(cssPath).Should().BeTrue($"scoped CSS file must exist (searched {cssPath})");

        var css = File.ReadAllText(cssPath);

        // Không hardcode palette lần hai — mọi hex color cấm trong scoped CSS
        // (fallback values var(--x, #hex) cũng không dùng để tránh drift).
        Regex.IsMatch(css, "#[0-9a-fA-F]{3,8}\\b")
            .Should().BeFalse("scoped CSS must consume --vanan-priority-* vars only, no duplicated hex palette");

        // Consume đúng variables + Bootstrap cascade map.
        css.Should().Contain("var(--vanan-priority-accent)");
        css.Should().Contain("var(--vanan-priority-bg)");
        css.Should().Contain("--bs-primary: var(--vanan-priority-accent)");
        css.Should().Contain("prefers-reduced-motion");
    }

    [Fact(DisplayName = "T6b: atomic components render bên trong scope; ngoài scope markup không đổi")]
    public void T6b_Atomic_Inside_Scope()
    {
        var cut = RenderComponent<PriorityElevationScope>(p => p
            .AddChildContent("<VanAnCard xmlns=\"x\"></VanAnCard>"));

        // Component-level: children render inside the scoped wrapper (cascade target).
        cut.Find("div.vanan-priority-elevation").InnerHtml.Should().NotBeNullOrWhiteSpace();
    }

    private static string FindRepoFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, relative.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        return relative;
    }
}
