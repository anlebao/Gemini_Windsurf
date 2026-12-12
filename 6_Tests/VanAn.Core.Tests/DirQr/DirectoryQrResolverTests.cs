using VanAn.Directory.Services;
using Xunit;

namespace VanAn.Core.Tests.DirQr
{
    /// <summary>
    /// DIR-QR (task_dir_qr_scan.md §4): DirectoryQrResolver classification table.
    /// TDD — viết trước, xem fail, mới implement.
    /// </summary>
    public class DirectoryQrResolverTests
    {
        private static DirectoryQrResolver Create() =>
            new(defaultDomain: "shopai.timlathay.com");

        // T1: combo URL trên tenant domain của hệ sinh thái → Kind=Combo, giữ nguyên URL
        [Fact]
        public void T1_ComboUrl_OnVanAnDomain_ReturnsComboWithUrl()
        {
            var r = Create().Resolve("https://commienphi.timlathay.com/combo/ABC123");
            Assert.Equal(QrTargetKind.Combo, r.Kind);
            Assert.Equal("https://commienphi.timlathay.com/combo/ABC123", r.Url);
        }

        // T2: store URL + ?ref= giữ nguyên (referral pipeline)
        [Fact]
        public void T2_StoreUrl_KeepsRefParam()
        {
            var r = Create().Resolve("https://diemthuong2.khachvip.online/store/slug-x?ref=QR01");
            Assert.Equal(QrTargetKind.Store, r.Kind);
            Assert.Equal("https://diemthuong2.khachvip.online/store/slug-x?ref=QR01", r.Url);
        }

        // T3: URL ngoài hệ sinh thái → ExternalUrl (UI confirm trước khi mở)
        [Fact]
        public void T3_ForeignUrl_ReturnsExternalUrl()
        {
            var r = Create().Resolve("https://evil.example.com/phish");
            Assert.Equal(QrTargetKind.ExternalUrl, r.Kind);
            Assert.Equal("https://evil.example.com/phish", r.Url);
        }

        // T4: relative path /store/x → ghép default domain
        [Fact]
        public void T4_RelativeStorePath_ResolvesWithDefaultDomain()
        {
            var r = Create().Resolve("/store/slug-x");
            Assert.Equal(QrTargetKind.Store, r.Kind);
            Assert.Equal("https://shopai.timlathay.com/store/slug-x", r.Url);
        }

        // T5: scheme nguy hiểm → Invalid, KHÔNG bao giờ emit URL để window.open
        [Theory]
        [InlineData("javascript:alert(1)")]
        [InlineData("data:text/html;base64,PGI+aGk=")]
        [InlineData("ftp://files.example.com/x")]
        public void T5_DangerousScheme_ReturnsInvalid(string raw)
        {
            var r = Create().Resolve(raw);
            Assert.Equal(QrTargetKind.Invalid, r.Kind);
            Assert.Null(r.Url);
        }

        // T6: text thường → SearchText (feed vào keyword search)
        [Fact]
        public void T6_PlainText_ReturnsSearchText()
        {
            var r = Create().Resolve("cafe ngon");
            Assert.Equal(QrTargetKind.SearchText, r.Kind);
            Assert.Equal("cafe ngon", r.Keyword);
            Assert.Null(r.Url);
        }

        // T7: rỗng/whitespace → Invalid
        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(null)]
        public void T7_Empty_ReturnsInvalid(string? raw)
        {
            var r = Create().Resolve(raw!);
            Assert.Equal(QrTargetKind.Invalid, r.Kind);
        }

        // T8: VanAn domain + path lạ → vẫn mở (internal), Kind=VanAnOther
        [Fact]
        public void T8_VanAnDomain_UnknownPath_StillOpens()
        {
            var r = Create().Resolve("https://timlathay.com/xyz");
            Assert.Equal(QrTargetKind.VanAnOther, r.Kind);
            Assert.Equal("https://timlathay.com/xyz", r.Url);
        }

        // Bổ sung: subdomain whitelist — *.timlathay.com / *.khachvip.online phải match
        [Fact]
        public void Subdomain_Whitelisted()
        {
            var r = Create().Resolve("https://hoptacxa.timlathay.com/membership/register/abc");
            Assert.Equal(QrTargetKind.Membership, r.Kind);
        }

        // Case-insensitive host + path
        [Fact]
        public void CaseInsensitive_HostAndPath()
        {
            var r = Create().Resolve("HTTPS://TIMLATHAY.COM/STORE/X");
            Assert.Equal(QrTargetKind.Store, r.Kind);
        }

        // ExtraHosts config — tenant custom domain vẫn coi là VanAn
        [Fact]
        public void ExtraHost_TenantDomain_TreatedAsInternal()
        {
            var r = new DirectoryQrResolver("shopai.timlathay.com", new[] { "comngon.vn" })
                .Resolve("https://comngon.vn/combo/K1");
            Assert.Equal(QrTargetKind.Combo, r.Kind);
        }
    }
}
