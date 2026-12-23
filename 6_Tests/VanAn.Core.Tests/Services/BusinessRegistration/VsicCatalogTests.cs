using FluentAssertions;
using VanAn.CoreHub.Services.BusinessRegistration;
using Xunit;

namespace VanAn.Core.Tests.Services.BusinessRegistration;

/// <summary>
/// BR-10: VSIC token-search — query nhiều từ không liền nhau vẫn phải match
/// (trước đây substring nguyên cụm nên "dịch vụ công nghệ thông tin" không ra kết quả).
/// </summary>
public class VsicCatalogTests
{
    private readonly VsicCatalog _catalog = new();

    [Fact(DisplayName = "Search_ByCodePrefix_ReturnsMatches")]
    public void Search_CodePrefix()
    {
        var results = _catalog.Search("62");
        results.Should().NotBeEmpty();
        results.Should().OnlyContain(v => v.Code.StartsWith("62"));
    }

    [Fact(DisplayName = "Search_MultiTokenVietnamese_MatchesNonContiguousWords")]
    public void Search_MultiToken_MatchesNonContiguous()
    {
        // "dịch vụ công nghệ thông tin" — các từ không liền nhau trong tên ngành 6209
        // ("hoạt động công nghệ thông tin và dịch vụ khác về máy vi tính")
        var results = _catalog.Search("dịch vụ công nghệ thông tin");
        results.Should().NotBeEmpty("token-AND matching phải tìm ra ngành dù các từ không liền nhau");
    }

    [Fact(DisplayName = "Search_DiacriticInsensitive")]
    public void Search_NoDiacritics()
    {
        var withMarks = _catalog.Search("nha hang");
        var withoutMarks = _catalog.Search("nhà hàng");
        withMarks.Should().BeEquivalentTo(withoutMarks, "normalize bỏ dấu hai phía");
    }

    [Fact(DisplayName = "Search_TokenAnd_ExcludesPartialMatches")]
    public void Search_AllTokensRequired()
    {
        // "nhà hàng" phải chứa cả "nha" lẫn "hang" — ngành chỉ có 1 trong 2 từ không được trả về
        var results = _catalog.Search("nhà hàng");
        results.Should().NotBeEmpty();
        foreach (var r in results)
        {
            var norm = VsicCatalogTestAccess.Normalize(r.Name);
            norm.Should().Contain("nha").And.Contain("hang");
        }
    }

    [Fact(DisplayName = "Search_CodeMatch_RanksBeforeTokenMatches")]
    public void Search_CodeRankedFirst()
    {
        var results = _catalog.Search("620");
        if (results.Count > 0)
            results[0].Code.Should().StartWith("620");
    }

    private static class VsicCatalogTestAccess
    {
        public static string Normalize(string s)
        {
            var m = typeof(VsicCatalog).GetMethod("Normalize",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
            return (string)m.Invoke(null, new object[] { s })!;
        }
    }
}
