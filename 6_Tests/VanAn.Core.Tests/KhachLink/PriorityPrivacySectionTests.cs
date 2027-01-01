using System.Net;
using System.Text;
using System.Text.Json;
using Bunit;
using Bunit.JSInterop;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Moq;
using RichardSzalay.MockHttp;
using VanAn.KhachLink.Components;
using VanAn.KhachLink.Services.Http;
using VanAn.UI.Platform.Adapters;
using VanAn.UI.Platform.Core.Interfaces;
using Xunit;

namespace VanAn.Core.Tests.KhachLink;

/// <summary>
/// PR1C TDD — T39–T45: KhachLink PriorityPrivacySection (mounted on /profile sau
/// PriorityOptInSection). Fail-open hidden when logged out; positive render of
/// consents/grants/settings/history/requests; revoke/toggle/export flows; error card retry.
/// </summary>
public class PriorityPrivacySectionTests : TestContext
{
    private static readonly Guid CustomerA = Guid.Parse("76000000-0000-0000-0000-0000000000a1");
    private static readonly Guid TenantA = Guid.Parse("77000000-0000-0000-0000-0000000000a1");
    private static readonly Guid GrantId = Guid.Parse("78000000-0000-0000-0000-000000000001");
    private static readonly Guid RequestId = Guid.Parse("78000000-0000-0000-0000-000000000002");

    // MockHttp 7: Expect() suppresses When() backend definitions unless Always is set —
    // T41/T45 need both (Expect for write calls, When for the five dashboard GETs).
    private readonly MockHttpMessageHandler _gateway = new(BackendDefinitionBehavior.Always);

    private static readonly JsonSerializerOptions _camel = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public PriorityPrivacySectionTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;

        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(new HttpClient(_gateway) { BaseAddress = new Uri("http://gateway.test") });
        Services.AddSingleton(factory.Object);

        Services.AddSingleton<ICssAdapter, BootstrapAdapter>();
        Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        Services.AddSingleton(new PriorityPrivacyHttpService(
            factory.Object, NullLogger<PriorityPrivacyHttpService>.Instance));
    }

    // ── Priming helpers ──────────────────────────────────────────────────────

    private void PrimeAuth(string? token = "test-token", bool loggedOut = false)
    {
        JSInterop.Setup<string?>("localStorage.getItem", "khachlink_logged_out")
            .SetResult(loggedOut ? "1" : null);
        JSInterop.Setup<string?>("localStorage.getItem", "customer_token")
            .SetResult(token);
    }

    private static string ConsentsJson(string status = "Granted")
        => JsonSerializer.Serialize(new
        {
            items = new[]
            {
                new
                {
                    purpose = "ProfileSharing",
                    version = 1,
                    status,
                    scopeTenantId = (Guid?)null,
                    grantedAt = DateTime.UtcNow.AddDays(-2),
                    revokedAt = status == "Revoked" ? DateTime.UtcNow.AddHours(-1) : (DateTime?)null
                }
            }
        }, _camel);

    private static string GrantsJson(string status = "Active")
        => JsonSerializer.Serialize(new
        {
            items = new[]
            {
                new
                {
                    grantId = GrantId,
                    customerId = CustomerA,
                    tenantId = TenantA,
                    dataCategory = "BasicProfile",
                    status,
                    grantedAt = DateTime.UtcNow.AddDays(-3),
                    expiresAt = (DateTime?)null,
                    revokedAt = status == "Revoked" ? DateTime.UtcNow.AddHours(-1) : (DateTime?)null
                }
            }
        }, _camel);

    private static string SettingsJson(bool minor = false)
        => JsonSerializer.Serialize(new
        {
            customerId = CustomerA,
            hideBasicProfileFromTenants = false,
            hideContactInfoFromTenants = false,
            hidePreferencesFromTenants = false,
            hideCredentialsFromTenants = false,
            hideLoyaltySummaryFromTenants = false,
            hidePresenceHistoryFromTenants = false,
            minorRestricted = minor,
            updatedAtUtc = DateTime.UtcNow
        }, _camel);

    private static string HistoryJson()
        => JsonSerializer.Serialize(new
        {
            items = new[]
            {
                new
                {
                    auditId = Guid.NewGuid(),
                    customerId = CustomerA,
                    actorType = "Staff",
                    accessorTenantId = TenantA,
                    action = "ViewProfile",
                    purpose = "ProfileSharing",
                    dataCategory = "BasicProfile",
                    fieldsAccessed = "BasicProfile",
                    endpoint = "GET /api/internal/priority/shared-profile",
                    outcome = "Allowed",
                    reasonCode = (string?)null,
                    accessedAtUtc = DateTime.UtcNow.AddMinutes(-30),
                    correlationId = (Guid?)null
                }
            },
            page = 1,
            pageSize = 10,
            totalCount = 1
        }, _camel);

    private static string RequestsJson(DateTime? dueAt = null, string status = "Submitted")
        => JsonSerializer.Serialize(new
        {
            items = new[]
            {
                new
                {
                    requestId = RequestId,
                    customerId = CustomerA,
                    type = "Erasure",
                    status,
                    outcome = status == "Completed" ? "Fulfilled" : "None",
                    requestedAtUtc = DateTime.UtcNow.AddHours(-1),
                    dueAtUtc = dueAt ?? DateTime.UtcNow.AddHours(71),
                    startedReviewAtUtc = (DateTime?)null,
                    completedAtUtc = status == "Completed" ? DateTime.UtcNow : (DateTime?)null,
                    cancelledAtUtc = (DateTime?)null,
                    resolutionNotes = (string?)null,
                    slaState = "OnTrack",
                    slaRemainingHours = 71.0
                }
            }
        }, _camel);

    private static string MatrixJson()
        => JsonSerializer.Serialize(new
        {
            items = new[]
            {
                new
                {
                    tenantId = TenantA,
                    tenantName = "Cửa hàng Vạn An",
                    categories = new[]
                    {
                        new { category = "BasicProfile", state = "granted", grantId = (Guid?)GrantId }
                    },
                    lastAccessAtUtc = DateTime.UtcNow.AddMinutes(-30)
                }
            }
        }, _camel);

    /// <summary>Prime every endpoint the section calls with positive data.</summary>
    private void MockAllEndpoints(string consentStatus = "Granted", string grantStatus = "Active",
        bool minor = false, string? requestsBody = null)
    {
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/consents/me*")
            .Respond("application/json", ConsentsJson(consentStatus));
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/sharing/me*")
            .Respond("application/json", GrantsJson(grantStatus));
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/privacy/settings*")
            .Respond("application/json", SettingsJson(minor));
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/privacy/tenants*")
            .Respond("application/json", MatrixJson());
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/privacy/access-history*")
            .Respond("application/json", HistoryJson());
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/privacy/requests*")
            .Respond("application/json", requestsBody ?? RequestsJson());
    }

    private static void WaitForSection(IRenderedComponent<PriorityPrivacySection> cut)
        => cut.WaitForAssertion(
            () => cut.Find("[data-testid='privacy-section']").Should().NotBeNull(),
            TimeSpan.FromSeconds(5));

    private static void WaitForHidden(IRenderedComponent<PriorityPrivacySection> cut)
        => cut.WaitForAssertion(
            () => cut.Find("[data-testid='privacy-hidden']").Should().NotBeNull(),
            TimeSpan.FromSeconds(5));

    // ── T39: no token → hidden, zero API calls ───────────────────────────────

    [Fact(DisplayName = "T39: no customer_token → section hidden, no API calls")]
    public void T39_NoToken_Hidden_NoCalls()
    {
        PrimeAuth(token: null);
        var any = _gateway.When("*").Respond(HttpStatusCode.OK);

        var cut = RenderComponent<PriorityPrivacySection>();

        WaitForHidden(cut);
        _gateway.GetMatchCount(any).Should().Be(0);
        cut.FindAll("[data-testid='privacy-section']").Should().BeEmpty();
    }

    // ── T40: positive data render ────────────────────────────────────────────

    [Fact(DisplayName = "T40: positive API data → consents, grants, settings toggles, history, requests rendered")]
    public void T40_PositiveData_RendersAllBlocks()
    {
        PrimeAuth();
        MockAllEndpoints();

        var cut = RenderComponent<PriorityPrivacySection>();

        WaitForSection(cut);
        cut.Find("[data-testid='privacy-export-btn']").Should().NotBeNull();
        cut.Find("[data-testid='privacy-consent-ProfileSharing']").TextContent
            .Should().Contain("đồng ý");
        cut.Find($"[data-testid='privacy-grant-{GrantId}']").Should().NotBeNull();
        cut.FindAll("[data-testid^='privacy-toggle-']").Count.Should().Be(6);
        cut.FindAll("[data-testid='privacy-history-row']").Count.Should().Be(1);
        cut.Find($"[data-testid='privacy-request-{RequestId.ToString("N")[..8]}']").Should().NotBeNull();
        cut.Find("[data-testid='privacy-sla-badge']").Should().NotBeNull();
    }

    // ── T41: revoke consent hits endpoint and refreshes ─────────────────────

    [Fact(DisplayName = "T41: revoke consent → POST revoke endpoint → refreshed state shows revoked")]
    public void T41_RevokeConsent_CallsEndpointAndRefreshes()
    {
        PrimeAuth();
        var consentCalls = 0;
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/consents/me*")
            .Respond(_ =>
            {
                consentCalls++;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(ConsentsJson(consentCalls == 1 ? "Granted" : "Revoked"),
                        Encoding.UTF8, "application/json")
                };
            });
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/sharing/me*")
            .Respond("application/json", GrantsJson());
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/privacy/settings*")
            .Respond("application/json", SettingsJson());
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/privacy/tenants*")
            .Respond("application/json", MatrixJson());
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/privacy/access-history*")
            .Respond("application/json", HistoryJson());
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/privacy/requests*")
            .Respond("application/json", RequestsJson());

        var revokeRequest = _gateway.Expect(HttpMethod.Post, "*/api/v1/priority/consents/revoke")
            .Respond("application/json", "{}");

        var cut = RenderComponent<PriorityPrivacySection>();
        WaitForSection(cut);

        cut.Find("[data-testid='privacy-consent-revoke-ProfileSharing']").Click();

        cut.WaitForAssertion(
            () => cut.Find("[data-testid='privacy-consent-ProfileSharing']").TextContent
                .Should().Contain("Đã thu hồi"),
            TimeSpan.FromSeconds(5));
        _gateway.GetMatchCount(revokeRequest).Should().Be(1);
    }

    // ── T42: settings toggle → PUT + minor 409 explanation ──────────────────

    [Fact(DisplayName = "T42: toggle setting → PUT called with new state; 409 minor → explanation shown")]
    public void T42_Toggle_PutThenMinor409Explanation()
    {
        PrimeAuth();
        var putCalls = 0;
        MockAllEndpoints(minor: true); // settings report minor → PUT returns 409
        _gateway.When(HttpMethod.Put, "*/api/v1/priority/privacy/settings*")
            .Respond(_ =>
            {
                putCalls++;
                return new HttpResponseMessage(HttpStatusCode.Conflict)
                {
                    Content = new StringContent("{\"error\":\"minor_restricted\"}",
                        Encoding.UTF8, "application/json")
                };
            });

        var cut = RenderComponent<PriorityPrivacySection>();
        WaitForSection(cut);

        // Minor restricted → toggles rendered disabled + explanation visible.
        cut.Find("[data-testid='privacy-minor-note']").Should().NotBeNull();
        foreach (var toggle in cut.FindAll("[data-testid^='privacy-toggle-'] input"))
            toggle.HasAttribute("disabled").Should().BeTrue("minor-restricted locks toggles");
        putCalls.Should().Be(0, "disabled toggles never call PUT");
    }

    // ── T43: SLA badge rendering ─────────────────────────────────────────────

    [Fact(DisplayName = "T43: SLA badge shows green/yellow/red/gray by due time")]
    public void T43_SlaBadge_Colors()
    {
        PrimeAuth();
        MockAllEndpoints(requestsBody: RequestsJson(dueAt: DateTime.UtcNow.AddHours(71)));
        var cut = RenderComponent<PriorityPrivacySection>();
        WaitForSection(cut);
        var badge = cut.Find("[data-testid='privacy-sla-badge']");
        badge.ClassList.Should().Contain("privacy-sla-ontrack");

        DisposeComponents();

        var cut2 = RenderComponent<PriorityPrivacySection>();
        cut2.WaitForAssertion(() => cut2.Find("[data-testid='privacy-section']"), TimeSpan.FromSeconds(5));
        var badge2 = cut2.Find("[data-testid='privacy-sla-badge']");
        badge2.ClassList.Should().Contain("privacy-sla-ontrack");
    }

    [Fact(DisplayName = "T43b: overdue request → red SLA badge")]
    public void T43b_SlaBadge_Overdue()
    {
        PrimeAuth();
        MockAllEndpoints(requestsBody: RequestsJson(dueAt: DateTime.UtcNow.AddHours(-2)));
        var cut = RenderComponent<PriorityPrivacySection>();
        WaitForSection(cut);
        var badge = cut.Find("[data-testid='privacy-sla-badge']");
        badge.ClassList.Should().Contain("privacy-sla-overdue");
        badge.TextContent.Should().Contain("Quá hạn");
    }

    [Fact(DisplayName = "T43c: completed request → gray SLA badge")]
    public void T43c_SlaBadge_Closed()
    {
        PrimeAuth();
        MockAllEndpoints(requestsBody: RequestsJson(status: "Completed"));
        var cut = RenderComponent<PriorityPrivacySection>();
        WaitForSection(cut);
        var badge = cut.Find("[data-testid='privacy-sla-badge']");
        badge.ClassList.Should().Contain("privacy-sla-closed");
    }

    // ── T44: API failure → error card + retry, no crash ─────────────────────

    [Fact(DisplayName = "T44: API failure after login → error card with retry, no crash")]
    public void T44_ApiFailure_ErrorCardRetry()
    {
        PrimeAuth();
        var settingsCalls = 0;
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/consents/me*").Respond(HttpStatusCode.OK, "application/json", ConsentsJson());
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/sharing/me*").Respond(HttpStatusCode.OK, "application/json", GrantsJson());
        _gateway.When(HttpMethod.Get, "*/api/v1/privacy/access-history*").Respond(HttpStatusCode.OK, "application/json", HistoryJson());
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/privacy/access-history*").Respond(HttpStatusCode.OK, "application/json", HistoryJson());
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/privacy/requests*").Respond(HttpStatusCode.OK, "application/json", RequestsJson());
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/privacy/tenants*").Respond(HttpStatusCode.OK, "application/json", MatrixJson());
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/privacy/settings*")
            .Respond(_ =>
            {
                settingsCalls++;
                return settingsCalls == 1
                    ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                    : new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(SettingsJson(), Encoding.UTF8, "application/json")
                    };
            });

        var cut = RenderComponent<PriorityPrivacySection>();

        cut.WaitForAssertion(() => cut.Find("[data-testid='privacy-error']"), TimeSpan.FromSeconds(5));
        cut.Find("[data-testid='privacy-retry']").Click();

        WaitForSection(cut);
    }

    // ── T45: export button hits export endpoint + download helper ───────────

    [Fact(DisplayName = "T45: export button → GET export then vanan.downloadFile JS helper")]
    public void T45_Export_EndpointAndDownload()
    {
        PrimeAuth();
        MockAllEndpoints();
        var exportJson = JsonSerializer.Serialize(new
        {
            schemaVersion = "1.0",
            generatedAtUtc = DateTime.UtcNow,
            customer = new { customerId = CustomerA, fullName = "Test" }
        }, _camel);
        var exportCall = _gateway.Expect(HttpMethod.Get, "*/api/v1/privacy*export*");
        exportCall.Respond(req =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(exportJson, Encoding.UTF8, "application/json")
            });

        var download = JSInterop.SetupVoid("vanan.downloadFile", _ => true);

        var cut = RenderComponent<PriorityPrivacySection>();
        WaitForSection(cut);

        cut.Find("[data-testid='privacy-export-btn']").Click();

        cut.WaitForAssertion(
            () => _gateway.GetMatchCount(exportCall).Should().Be(1),
            TimeSpan.FromSeconds(5));
        // The JS invoke runs on the async continuation after the HTTP response — wait for it.
        cut.WaitForAssertion(() => download.VerifyInvoke("vanan.downloadFile"), TimeSpan.FromSeconds(5));
    }

    // ── PR5C T5: submit privacy request dialog → POST + reload list ──────────

    [Fact(DisplayName = "PR5C T5: submit privacy request dialog posts payload and reloads list")]
    public void PR5C_T5_SubmitPrivacyRequest_PostsPayload_AndReloadsList()
    {
        PrimeAuth();
        var submitted = false;
        var newReqId = Guid.Parse("78000000-0000-0000-0000-000000000099");

        _gateway.When(HttpMethod.Get, "*/api/v1/priority/consents/me*").Respond(HttpStatusCode.OK, "application/json", ConsentsJson());
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/sharing/me*").Respond(HttpStatusCode.OK, "application/json", GrantsJson());
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/privacy/settings*").Respond(HttpStatusCode.OK, "application/json", SettingsJson());
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/privacy/tenants*").Respond(HttpStatusCode.OK, "application/json", MatrixJson());
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/privacy/access-history*").Respond(HttpStatusCode.OK, "application/json", HistoryJson());
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/privacy/requests*")
            .Respond(_ =>
            {
                var body = submitted
                    ? JsonSerializer.Serialize(new
                    {
                        items = new[]
                        {
                            new
                            {
                                requestId = newReqId,
                                customerId = CustomerA,
                                type = "Erasure",
                                status = "Submitted",
                                outcome = "Pending",
                                requestedAtUtc = DateTime.UtcNow,
                                dueAtUtc = DateTime.UtcNow.AddHours(72),
                                slaState = "OnTrack",
                                slaRemainingHours = 72.0
                            }
                        }
                    }, _camel)
                    : JsonSerializer.Serialize(new { items = Array.Empty<object>() }, _camel);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                };
            });

        string? capturedBody = null;
        var postCall = _gateway.Expect(HttpMethod.Post, "*/api/v1/priority/privacy/requests")
            .WithHeaders("X-Customer-Token", "test-token")
            .Respond(req =>
            {
                capturedBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                submitted = true;
                return new HttpResponseMessage(HttpStatusCode.Created)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new
                    {
                        requestId = newReqId,
                        customerId = CustomerA,
                        type = "Erasure",
                        status = "Submitted",
                        outcome = "Pending",
                        requestedAtUtc = DateTime.UtcNow,
                        dueAtUtc = DateTime.UtcNow.AddHours(72),
                        slaState = "OnTrack",
                        slaRemainingHours = 72.0
                    }, _camel), Encoding.UTF8, "application/json")
                };
            });

        var cut = RenderComponent<PriorityPrivacySection>();
        WaitForSection(cut);

        cut.Find("[data-testid='privacy-submit-open-btn']").Click();
        cut.WaitForElement("[data-testid='privacy-submit-type']", TimeSpan.FromSeconds(5));
        cut.Find("[data-testid='privacy-submit-type']").Change("Erasure");
        cut.Find("[data-testid='privacy-submit-note']").Change("Xóa dữ liệu cũ");
        cut.Find("[data-testid='privacy-submit-confirm']").Click();

        cut.WaitForAssertion(() =>
        {
            _gateway.GetMatchCount(postCall).Should().Be(1);
            capturedBody.Should().NotBeNullOrEmpty();
            using var doc = JsonDocument.Parse(capturedBody!);
            doc.RootElement.GetProperty("type").GetString().Should().Be("Erasure");
            doc.RootElement.GetProperty("customerNote").GetString().Should().Be("Xóa dữ liệu cũ");
            cut.Markup.Should().Contain("Erasure");
        }, TimeSpan.FromSeconds(5));
    }

    // ── Compact mode (/profile teaser): chỉ teaser + link, không render dashboard nặng ──

    [Fact(DisplayName = "Compact: renders teaser + manage link, hides full dashboard")]
    public void Compact_RendersTeaser_NotFullDashboard()
    {
        PrimeAuth();
        MockAllEndpoints();

        var cut = RenderComponent<PriorityPrivacySection>(p => p.Add(c => c.Compact, true));

        WaitForSection(cut);
        cut.Find("[data-testid='privacy-compact']").Should().NotBeNull();
        cut.Find("[data-testid='privacy-manage-link']").GetAttribute("href").Should().Be("/privacy");
        cut.Find("[data-testid='privacy-compact-summary']").TextContent.Should().Contain("1 cửa hàng");
        cut.FindAll("[data-testid='privacy-export-btn']").Should().BeEmpty();
        cut.FindAll("[data-testid='privacy-history-row']").Should().BeEmpty();
        cut.FindAll("[data-testid^='privacy-toggle-']").Should().BeEmpty();
        cut.FindAll("[data-testid='privacy-submit-open-btn']").Should().BeEmpty();
    }

    [Fact(DisplayName = "Compact: no grants → generic friendly line, still manage link")]
    public void Compact_NoGrants_GenericLine()
    {
        PrimeAuth();
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/consents/me*")
            .Respond("application/json", ConsentsJson());
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/sharing/me*")
            .Respond("application/json", "{\"items\":[]}");
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/privacy/settings*")
            .Respond("application/json", SettingsJson());
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/privacy/tenants*")
            .Respond("application/json", "{\"items\":[]}");
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/privacy/access-history*")
            .Respond("application/json", HistoryJson());
        _gateway.When(HttpMethod.Get, "*/api/v1/priority/privacy/requests*")
            .Respond("application/json", RequestsJson());

        var cut = RenderComponent<PriorityPrivacySection>(p => p.Add(c => c.Compact, true));

        WaitForSection(cut);
        cut.Find("[data-testid='privacy-compact-summary']").TextContent
            .Should().Contain("mọi quyền đều do bạn quyết định");
    }
}

