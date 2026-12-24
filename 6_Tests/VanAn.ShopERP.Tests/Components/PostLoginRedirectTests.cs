using FluentAssertions;
using VanAn.KhachLink.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Components;

/// <summary>PR-A2: returnUrl sanitize — local path pass, external/control reject, fallback đúng.</summary>
public class PostLoginRedirectTests
{
    [Theory]
    [InlineData("/priority/checkin/11111111-1111-1111-1111-111111111111")]
    [InlineData("/priority")]
    [InlineData("/store/abc?x=1")]
    public void Valid_LocalPath_Passes(string url)
        => PostLoginRedirect.Sanitize(url).Should().Be(url);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_FallsBack(string? url)
        => PostLoginRedirect.Sanitize(url).Should().Be("/profile");

    [Theory]
    [InlineData("https://evil.com/x")]
    [InlineData("//evil.com/x")]
    [InlineData("javascript:alert(1)")]
    [InlineData("priority")]
    public void External_OrInvalid_FallsBack(string url)
        => PostLoginRedirect.Sanitize(url).Should().Be("/profile");

    [Fact]
    public void CustomFallback_Used()
        => PostLoginRedirect.Sanitize(null, "/priority").Should().Be("/priority");
}
