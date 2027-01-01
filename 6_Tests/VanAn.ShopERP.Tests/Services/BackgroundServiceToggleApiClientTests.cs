using FluentAssertions;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using System.Security.Claims;
using VanAn.CoreHub.Services;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Services;

/// <summary>
/// QC BLOCKER-1 (PromoCampaignJob frozen): background workers call
/// IsEnabledAsync without ambient auth → MintSystemAdminTokenAsync threw
/// "user '' has no stable GUID identity" → poll cycle aborted every 30s.
/// IsEnabledAsync must FAIL OPEN (toggle semantics = default ON) instead
/// of freezing every job.
/// </summary>
public class BackgroundServiceToggleApiClientTests
{
    /// <summary>Simulates a background-worker scope — anonymous ClaimsPrincipal, no GUID sub.</summary>
    private sealed class AnonymousAuthStateProvider : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync()
            => Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity())));
    }

    private static BackgroundServiceToggleApiClient Sut(IMemoryCache? cache = null)
    {
        var httpFactory = new Mock<IHttpClientFactory>();
        _ = httpFactory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(new HttpClient());
        var config = new ConfigurationBuilder().Build();
        var jwt = new Mock<IJwtTokenService>();
        return new BackgroundServiceToggleApiClient(
            httpFactory.Object, config, jwt.Object,
            new AnonymousAuthStateProvider(),
            cache ?? new MemoryCache(new MemoryCacheOptions()),
            NullLogger<BackgroundServiceToggleApiClient>.Instance);
    }

    [Fact]
    public async Task IsEnabledAsync_AnonymousUser_ReturnsEnabledInsteadOfThrowing()
    {
        // Before fix: threw InvalidOperationException "no stable GUID identity" → job froze.
        var enabled = await Sut().IsEnabledAsync("PromoCampaignJob");
        _ = enabled.Should().BeTrue();
    }

    [Fact]
    public async Task IsEnabledAsync_AnonymousUser_FailOpenResultIsCached()
    {
        var cache = new MemoryCache(new MemoryCacheOptions());
        var sut = Sut(cache);

        var first = await sut.IsEnabledAsync("PrioritySessionTimeoutWorker");
        var second = await sut.IsEnabledAsync("PrioritySessionTimeoutWorker");

        _ = first.Should().BeTrue();
        _ = second.Should().BeTrue();
        _ = cache.TryGetValue("bg_toggle_PrioritySessionTimeoutWorker", out bool cached).Should().BeTrue();
        _ = cached.Should().BeTrue();
    }
}
