using VanAn.Shared.Domain.Aggregates.KhachLinkAggregate;
using Xunit;

namespace VanAn.Core.Tests.KhachLink;

/// <summary>
/// DV-1 (2026-12-12): KhachLinkNavFlags.ShowIdentityDocs — SystemAdmin toggle gate
/// section "Giấy tờ của tôi" trên KhachLink /profile (Customer Document Vault).
/// Default true ở mọi preset — instance muốn tắt thì untick trong admin.
/// Flag chỉ ẩn UI, không chặn API (giống 15 flag hiện tại).
/// </summary>
public class KhachLinkNavFlagsIdentityDocsTests
{
    [Fact(DisplayName = "DV-1-NF1: default ctor → ShowIdentityDocs = true (FullCommerce behavior)")]
    public void DefaultCtor_ShowIdentityDocs_True()
    {
        var flags = new KhachLinkNavFlags();
        Assert.True(flags.ShowIdentityDocs, "ShowIdentityDocs should default to true");
    }

    [Theory(DisplayName = "DV-1-NF2: mọi profile preset đều bật ShowIdentityDocs — vault dùng được ở mọi instance")]
    [InlineData(KhachLinkProfile.FullCommerce)]
    [InlineData(KhachLinkProfile.Directory)]
    [InlineData(KhachLinkProfile.Reseller)]
    [InlineData(KhachLinkProfile.Hoptacxa)]
    public void ForProfile_ShowIdentityDocs_True(KhachLinkProfile profile)
    {
        var flags = KhachLinkNavFlags.ForProfile(profile);
        Assert.True(flags.ShowIdentityDocs, $"ShowIdentityDocs should be true for {profile} preset");
    }
}
