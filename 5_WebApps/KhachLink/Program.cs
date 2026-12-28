using VanAn.Shared.Services;
using VanAn.UI.Platform.Core.Interfaces;
using VanAn.UI.Platform.Extensions;
using VanAn.UI.Platform.Services;
using VanAn.UI.Platform.Adapters;
using VanAn.KhachLink.Components;
using VanAn.KhachLink.Services;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("VanAn.Tests")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("VanAn.Integration.Tests")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("VanAn.Core.Tests")]

namespace VanAn.KhachLink
{
    public partial class Program
    {
        public static async Task Main(string[] args)
        {
            WebAssemblyHostBuilder builder = WebAssemblyHostBuilder.CreateDefault(args);
            builder.RootComponents.Add<App>("#app");
            builder.RootComponents.Add<HeadOutlet>("head::after");

            // UI Platform Services
            _ = builder.Services.AddScoped<ICssAdapter, BootstrapAdapter>();
            _ = builder.Services.AddScoped<IThemeProvider, ThemeProvider>();
            _ = builder.Services.AddScoped<ITenantService, TenantService>();

            // Realtime Platform P4 (F4): realtime chat/map clients + endpoint provider.
            // Derives the Gateway URL from the app origin — no per-deployment config needed.
            _ = builder.Services.AddRealtimePlatform();

            // AuthenticationStateProvider: KhachLink WASM is customer-facing (no server auth).
            // Anonymous stub satisfies TenantService's dependency; tenant context comes from
            // LastInteractionService (localStorage), not auth claims.
            _ = builder.Services.AddScoped<AuthenticationStateProvider, AnonymousAuthenticationStateProvider>();

            // Register KhachLink HTTP-backed services (call Gateway, no direct DB access)
            // ARCHITECTURAL NOTE: KhachLink MUST use HTTP via Gateway only â€” no CoreHub DI.
            _ = builder.Services.AddScoped<IOrderWorkflowService, Services.Http.OrderWorkflowHttpService>();
            _ = builder.Services.AddScoped<ISocialCampaignService, Services.Http.SocialCampaignHttpService>();

            // ShopConfigHttpService (Phase 2 â€” product-based, HTTP via Gateway only).
            _ = builder.Services.AddScoped<Services.Http.ShopConfigHttpService>();

            // TenantProfileHttpService (2026-07-21): /store/{slug} page data loader.
            _ = builder.Services.AddScoped<Services.Http.TenantProfileHttpService>();

            // BCT Compliance G3: storefront legal disclosure + policy pages (HTTP-only via Gateway).
            _ = builder.Services.AddScoped<Services.Http.StoreLegalHttpService>();

            // Crawl-to-Onboard Phase 6 (O1): GPKD image upload for Claim form.
            _ = builder.Services.AddScoped<Services.Http.ImageUploadService>();

            // Crawl-to-Onboard Phase 6: Tenant claim submission service.
            _ = builder.Services.AddScoped<Services.Http.ClaimHttpService>();

            // Self-Serve Onboarding P1 (2026-11-09): /onboard wizard — signup submit/status/flags.
            _ = builder.Services.AddScoped<Services.Http.MerchantSignupHttpService>();
            // Membership Infrastructure (2026-09-29): Hồ sơ xin gia nhập HTX + consent (SRS §7, §14).
            _ = builder.Services.AddScoped<Services.Http.MembershipHttpService>();
            // DV-1 (2026-12-10): Customer Document Vault — giấy tờ tái sử dụng cross-flow.
            _ = builder.Services.AddScoped<Services.Http.IdentityDocsHttpService>();
            // GTM Drill Machine W2 (2026-09-08): Merchant registration from demo/direct form.
            _ = builder.Services.AddScoped<Services.Http.RegistrationHttpService>();

            // Register Cart Services
            _ = builder.Services.AddScoped<Services.CartService>();
            _ = builder.Services.AddScoped<Services.CheckoutFlowState>();

            // Personalized DidYouMean (SRS v1.1): self-learning search corrections
            // trong localStorage — record-on-accept, resolve-before-search, undo.
            _ = builder.Services.AddScoped<VanAn.UI.Platform.Services.SearchCorrectionStore>();
            _ = builder.Services.AddScoped<VanAn.UI.Platform.Services.SearchResultCache>();

            // Booking P4 (SRS v1.1 MVP): scoped flow state 4 màn hình + Gateway public API client.
            _ = builder.Services.AddScoped<Services.BookingFlowState>();
            _ = builder.Services.AddScoped<Services.Http.BookingPublicHttpService>();

            // Task AI-P4 (SRS v1.1 §6.1): storefront AI chat client → Gateway /api/public/tenant-ai/*.
            _ = builder.Services.AddScoped<VanAn.UI.Platform.Components.Ai.IAiChatClient,
                Services.Http.TenantAiPublicHttpService>();
            // I3: platform concierge client → Gateway /api/public/concierge/* (ClientOverride
            // on AiChatWidget for non-store surfaces — Home, etc.).
            _ = builder.Services.AddScoped<Services.Http.ConciergeHttpService>();

            // Register PWA Services
            _ = builder.Services.AddScoped<Services.PWA.PWAService>();

            // Register HttpClient for Gateway communication
            // WASM: use AddHttpClient (supports IHttpClientFactory pattern matching Server code)
            var gatewayBaseUrl = builder.Configuration["Gateway:BaseUrl"]
                ?? builder.HostEnvironment.BaseAddress;
            // Instance Feature Gate (2026-11-27): mọi request → Gateway kèm X-KhachLink-Domain
            // (hostname hiện tại) để server resolve NavFlags kill-switch của portal này.
            _ = builder.Services.AddTransient<Services.Http.InstanceDomainHeaderHandler>();
            _ = builder.Services.AddHttpClient("gateway", client =>
            {
                client.BaseAddress = new Uri(gatewayBaseUrl);
            }).AddHttpMessageHandler<Services.Http.InstanceDomainHeaderHandler>();

            // Register Product Catalog Service
            _ = builder.Services.AddScoped<Services.Http.ProductHttpService>();

            // Phase 6: Catalog recommended API client
            _ = builder.Services.AddScoped<Services.Http.CatalogHttpService>();

            // KhachLink Full Flow W0: Shop feature toggle settings
            _ = builder.Services.AddScoped<Services.Http.ShopFeatureSettingsHttpService>();

            // BREAKFAST COMBO BC2: combo API client → ShopERP qua /shoperp/ YARP route.
            _ = builder.Services.AddScoped<Services.Http.ComboHttpService>();

            // PR2E (VanAn Priority VIP): vip/me client → ShopERP qua /shoperp/ YARP route.
            _ = builder.Services.AddScoped<Services.Http.VipHttpService>();

            // LIVESTREAM W2 (SRS G2): public playback info + storefront badge "ĐANG LIVE"
            _ = builder.Services.AddScoped<Services.Http.LivestreamHttpService>();

            // Storefront deny gate: anonymous metering balance check before Store render
            _ = builder.Services.AddScoped<Services.Http.MeteringCheckHttpService>();
            _ = builder.Services.AddScoped<Services.Http.PublicTopupHttpService>();

            // #100: KhachLink home page section toggles — GLOBAL (not tenant-scoped)
            _ = builder.Services.AddScoped<Services.Http.KhachLinkHomeSettingsHttpService>();

            // Tiered Auth Phase 3: Social auth + identity upgrade HTTP service
            _ = builder.Services.AddScoped<Services.Http.SocialAuthHttpService>();

            // 2026-11-26: Customer email-OTP login (Brevo) — anonymous otp/send + otp/verify
            _ = builder.Services.AddScoped<Services.Http.CustomerAuthHttpService>();
            _ = builder.Services.AddScoped<Services.Http.PriorityMagicHttpService>(); // PR-B: magic QR onboarding

            // CC-S1-T1/T2 (Sprint 1): Community Commerce HTTP service (nearby orders + accept)
            _ = builder.Services.AddScoped<Services.Http.CommunityHttpService>();
            // P4 (UI-10): ChatHttpService removed — ChatPanel is now a shim over the UI Platform
            // RealtimeChatPanel, which uses IRealtimeChatClient (RealtimeHttpAdapter).
            _ = builder.Services.AddScoped<Services.Http.WalletHttpService>();
            // Notification Hub (2026-10-15): inbox thông báo khách — Gateway /api/v1/notifications/customer
            _ = builder.Services.AddScoped<Services.Http.NotificationHttpService>();
            // Loyalty Alliance Phase 5B: cross-tenant alliance wallet (points) HTTP client
            _ = builder.Services.AddScoped<Services.Http.AllianceWalletHttpService>();
            // "Cửa hàng của tôi" (2026-11-28): list tenant đã mua + điểm/tenant — GET /api/customers/my-stores
            _ = builder.Services.AddScoped<Services.Http.MyStoresHttpService>();
            _ = builder.Services.AddScoped<Services.Http.MyConversationsHttpService>();
            // Loyalty mode resolver — KhachLink hides "Ví liên minh" UI when mode=Silo
            _ = builder.Services.AddScoped<Services.Http.LoyaltyModeHttpService>();
            // CC-S6-T5 — Collaborator SMS OTP verification
            _ = builder.Services.AddScoped<Services.Http.CollaboratorVerificationHttpService>();
            // #126 R2 Sprint 4: Guard QR Claim + Wallet API client
            _ = builder.Services.AddScoped<Services.Http.GuardQrApiClient>();
            // KhachLink Multi-Profile R1 Sprint 3: instance config by-domain resolver
            _ = builder.Services.AddScoped<Services.Http.KhachLinkInstanceHttpService>();
            _ = builder.Services.AddScoped<Services.Http.PriorityOnboardingHttpService>();
            _ = builder.Services.AddScoped<Services.Http.PriorityPrivacyHttpService>();
            _ = builder.Services.AddScoped<Services.Http.PriorityCredentialsHttpService>();
            // PR2A — door-QR priority check-in (HTTP via Gateway only; no direct DB access)
            _ = builder.Services.AddScoped<Services.Http.PriorityCheckInHttpService>();

            // PR3B: Priority membership/subscription (me | subscribe | cancel) via Gateway.
            _ = builder.Services.AddScoped<Services.Http.PriorityMembershipHttpService>();
            _ = builder.Services.AddScoped<Services.Http.PriorityGiftHttpService>();

            // PR4A: concierge call intents (voice/video grant) via Gateway.
            _ = builder.Services.AddScoped<Services.Http.IPriorityConciergeHttpService, Services.Http.PriorityConciergeHttpService>();

            // PR2C: Priority hub experience + scoped elevation cache (30–60s).
            _ = builder.Services.AddScoped<Services.Http.PriorityExperienceHttpService>();
            _ = builder.Services.AddScoped<Services.IPriorityElevationState, Services.PriorityElevationState>();
            // W2-1/W2-2 (2026-11-14): cooperative portal — instance context + public coop directory client
            _ = builder.Services.AddScoped<Services.InstanceContextService>();
            _ = builder.Services.AddScoped<Services.Http.CooperativeHttpService>();
            _ = builder.Services.AddScoped<Services.LocationTrackingService>();
            // ATRS-11 subset (Wave 2, 2026-11-16): security center — passkey/device/recovery codes
            _ = builder.Services.AddScoped<Services.Http.SecurityHttpService>();

            // Register Recently Viewed Service + LastInteractionService
            _ = builder.Services.AddScoped<Services.RecentlyViewedService>();
            _ = builder.Services.AddScoped<Services.LastInteractionService>();
            // W2-5 (FR-V6/V7): tenant-context resolution + render rule cho flagship features
            _ = builder.Services.AddScoped<Services.FeatureContextService>();
            // VOICE PRESENCE (2026-11-21): state bus giữa VoicePresencePanel (layout)
            // và VoiceCallPanel (chat) — scoped per circuit.
            _ = builder.Services.AddScoped<UI.Platform.Components.Realtime.VoiceCallCoordinator>();

            // Add Logging
            _ = builder.Services.AddLogging();

            await builder.Build().RunAsync();
        }
    }
}
