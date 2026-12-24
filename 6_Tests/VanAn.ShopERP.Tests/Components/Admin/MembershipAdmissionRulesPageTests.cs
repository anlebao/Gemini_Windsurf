using System.Net;
using System.Text;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Services;
using VanAn.ShopERP.Services;
using Xunit;
namespace VanAn.ShopERP.Tests.Components.Admin;

/// <summary>
/// HTX Admission Rules Phase 2c (task card: htx_admission_rules — 2026-12-24): bUnit cho
/// MembershipHtxProfile (rules config) + MembershipApplications (rule-check → override dialog).
/// </summary>
[Trait("Category", "AdminUI")]
public class MembershipAdmissionRulesPageTests : ComponentTestBase
{
    private static readonly Guid AppId = Guid.Parse("aaaa1111-0000-4000-8000-aaaaaaaaaaaa");
    private static readonly Guid RuleSetId = Guid.Parse("bbbb2222-0000-4000-8000-bbbbbbbbbbbb");

    private void RegisterClient(Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var httpClient = new HttpClient(new StubGatewayHandler(responder)) { BaseAddress = new Uri("http://localhost") };
        var httpFactory = new Mock<IHttpClientFactory>();
        httpFactory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(httpClient);
        Services.AddSingleton(new MembershipApiClient(
            httpFactory.Object, new ConfigurationBuilder().Build(), Mock.Of<IJwtTokenService>(),
            new TestAuthenticationStateProvider(), NullLogger<MembershipApiClient>.Instance));
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static string RuleSetJson(bool isActive = true) =>
        $$"""[{"id":"{{RuleSetId}}","membershipType":"OfficialMember","requiredVerificationLevel":"Level3Kyc","capitalFeeMustBeSatisfied":true,"allowedRegions":"Quận 1;Quận 3","allowedExpectedRoles":"Seller","maxActiveMembers":100,"effectiveFrom":"2026-12-01T00:00:00Z","isActive":{{isActive.ToString().ToLowerInvariant()}},"createdAt":"2026-12-01T00:00:00Z"}]""";

    private static string ApplicationJson() =>
        $$"""[{"id":"{{AppId}}","htxTenantId":"{{Guid.NewGuid()}}","applicantCustomerId":"{{Guid.NewGuid()}}","businessTenantId":null,"membershipType":"OfficialMember","status":"Submitted","fullName":"Nguyễn Văn A","phoneNumber":"0901234567","email":null,"region":"Quận 1","expectedRole":"Seller","identityVerificationLevel":"Level1Otp","consentVersion":"v1","charterVersion":"v1","capitalFeeStatus":"None","submittedAt":"2026-12-24T00:00:00Z","reviewedByUserId":null,"reviewedAt":null,"rejectionReason":null,"needInfoReason":null,"admissionOverrideReason":null,"admissionRuleViolationsSnapshot":null,"createdAt":"2026-12-20T00:00:00Z"}]""";

    private static string BlockerRuleCheckJson() =>
        """{"hasViolations":true,"hasBlockers":true,"violations":[{"code":"VerificationLevelInsufficient","severity":"Blocker","message":"Xác minh danh tính chưa đạt: yêu cầu tối thiểu KYC (Level 3), hiện tại OTP (Level 1)."}]}""";

    private static HttpResponseMessage ProfileResponder(HttpRequestMessage req)
    {
        var path = req.RequestUri!.AbsolutePath;
        if (path.EndsWith("htx-profile"))
            return Json("""{"id":"cccccccc-0000-4000-8000-cccccccccccc","htxTenantId":"dddddddd-0000-4000-8000-dddddddddddd","charterVersion":"v1.0","termsVersion":"v1.0","charterUrl":null}""");
        if (path.EndsWith("admission-rules") && req.Method == HttpMethod.Get)
            return Json(RuleSetJson());
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private static Func<HttpRequestMessage, HttpResponseMessage> ApplicationsResponder(string? ruleCheckJson) => req =>
    {
        var path = req.RequestUri!.AbsolutePath;
        if (path.EndsWith("applications") && req.Method == HttpMethod.Get)
            return Json(ApplicationJson());
        if (path.EndsWith("/members") && req.Method == HttpMethod.Get)
            return Json("[]");
        if (path.EndsWith("rule-check"))
            return ruleCheckJson is null ? Json("null") : Json(ruleCheckJson);
        if (path.EndsWith("approve") && req.Method == HttpMethod.Post)
            return Json($$"""{"memberId":"{{Guid.NewGuid()}}"}""");
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    };

    // ── MembershipHtxProfile — rules config section ─────────────────────────

    [Fact(DisplayName = "AR-BU1: HtxProfile render admission rules table với data thật")]
    public void HtxProfile_RendersAdmissionRules()
    {
        RegisterClient(ProfileResponder);
        var cut = RenderComponent<ShopERP.Components.Pages.Admin.MembershipHtxProfile>();
        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("Điều kiện kết nạp thành viên");
            cut.Markup.Should().Contain("Chính thức");
            cut.Markup.Should().Contain("KYC (L3)");
            cut.Markup.Should().Contain("Quận 1;Quận 3");
            cut.Markup.Should().Contain("Đang áp dụng");
        }, TimeSpan.FromSeconds(5));
    }

    // ── MembershipApplications — rule-check panel ───────────────────────────

    [Fact(DisplayName = "AR-BU2: Duyệt hồ sơ vi phạm blocker → override dialog hiển thị violations")]
    public void Approve_WithBlocker_ShowsOverrideDialog()
    {
        RegisterClient(ApplicationsResponder(BlockerRuleCheckJson()));
        var cut = RenderComponent<ShopERP.Components.Pages.Admin.MembershipApplications>();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Nguyễn Văn A"), TimeSpan.FromSeconds(5));

        var approveBtn = cut.FindAll("button.btn-success").First(b => b.TextContent.Contains("Duyệt"));
        approveBtn.Click();

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("Duyệt ngoại lệ");
            cut.Markup.Should().Contain("CHẶN");
            cut.Markup.Should().Contain("Xác minh danh tính chưa đạt");
        }, TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "AR-BU3: HTX chưa cấu hình rule (null) → approve trực tiếp không dialog")]
    public void Approve_NoRules_ApprovesDirectly()
    {
        RegisterClient(ApplicationsResponder(null));
        var cut = RenderComponent<ShopERP.Components.Pages.Admin.MembershipApplications>();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Nguyễn Văn A"), TimeSpan.FromSeconds(5));

        var approveBtn = cut.FindAll("button.btn-success").First(b => b.TextContent.Contains("Duyệt"));
        approveBtn.Click();

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("Đã duyệt");
            cut.Markup.Should().NotContain("Duyệt ngoại lệ");
        }, TimeSpan.FromSeconds(5));
    }

    private sealed class StubGatewayHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
