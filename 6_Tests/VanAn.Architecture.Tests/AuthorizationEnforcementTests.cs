using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace VanAn.Architecture.Tests;

/// <summary>
/// Wave 12: Authorization enforcement tests.
/// Uses reflection to verify that API controllers have [Authorize] attributes at the class
/// or method level, and that specific write operations are not left [AllowAnonymous].
/// These are lightweight, no-server tests — no DI startup, no network calls.
/// </summary>
[Trait("Category", "Authorization")]
public class AuthorizationEnforcementTests
{
    // ── Helpers ──────────────────────────────────────────────────────────────────────────

    private static IEnumerable<Type> GetControllers(Assembly assembly) =>
        assembly.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract
                        && (t.IsSubclassOf(typeof(ControllerBase)) || t.GetCustomAttribute<ApiControllerAttribute>() != null));

    private static bool HasClassLevelAuthorize(Type controller) =>
        controller.GetCustomAttribute<AuthorizeAttribute>() != null;

    private static bool HasClassLevelAllowAnonymous(Type controller) =>
        controller.GetCustomAttribute<AllowAnonymousAttribute>() != null;

    private static bool HasMethodLevelAuth(MethodInfo method) =>
        method.GetCustomAttribute<AuthorizeAttribute>() != null;

    private static bool IsAllowAnonymous(MethodInfo method) =>
        method.GetCustomAttribute<AllowAnonymousAttribute>() != null;

    private static bool IsHttpActionMethod(MethodInfo method) =>
        method.GetCustomAttribute<HttpGetAttribute>() != null
        || method.GetCustomAttribute<HttpPostAttribute>() != null
        || method.GetCustomAttribute<HttpPutAttribute>() != null
        || method.GetCustomAttribute<HttpDeleteAttribute>() != null
        || method.GetCustomAttribute<HttpPatchAttribute>() != null
        || method.GetCustomAttribute<RouteAttribute>() != null;

    private static IEnumerable<MethodInfo> GetActionMethods(Type controller) =>
        controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(IsHttpActionMethod);

    // ── Gateway Authorization Tests ───────────────────────────────────────────────────────

    private static Assembly GatewayAssembly =>
        // Force-load the assembly if not yet in the AppDomain (e.g., when no type from it has been used)
        AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => a.GetName().Name == "VanAn.Gateway")
        ?? Assembly.Load("VanAn.Gateway");

    [Fact(DisplayName = "W12-G1: BuildController must have class-level [Authorize]")]
    public void BuildController_MustHaveAuthorize()
    {
        var controller = GatewayAssembly.GetTypes()
            .Single(t => t.Name == "BuildController");

        Assert.True(HasClassLevelAuthorize(controller),
            "BuildController is missing [Authorize] at class level — Wave 12 fix required.");
    }

    [Fact(DisplayName = "W12-G2: LocalizationController must have class-level [Authorize]")]
    public void LocalizationController_MustHaveAuthorize()
    {
        var controller = GatewayAssembly.GetTypes()
            .Single(t => t.Name == "LocalizationController");

        Assert.True(HasClassLevelAuthorize(controller),
            "LocalizationController is missing [Authorize] at class level — Wave 12 fix required.");
    }

    [Fact(DisplayName = "W12-G3: OnboardingController must have class-level [Authorize]")]
    public void OnboardingController_MustHaveAuthorize()
    {
        var controller = GatewayAssembly.GetTypes()
            .Single(t => t.Name == "OnboardingController");

        Assert.True(HasClassLevelAuthorize(controller),
            "OnboardingController is missing [Authorize] at class level — Wave 12 fix required.");
    }

    [Fact(DisplayName = "W12-G4: ShopConfigController must have class-level [Authorize]")]
    public void ShopConfigController_MustHaveAuthorize()
    {
        var controller = GatewayAssembly.GetTypes()
            .Single(t => t.Name == "ShopConfigController");

        Assert.True(HasClassLevelAuthorize(controller),
            "ShopConfigController is missing [Authorize] at class level — Wave 12 fix required.");
    }

    [Fact(DisplayName = "W12-G5: VietQrController must be [AllowAnonymous] (KhachLink anonymous customer app)")]
    public void VietQrController_MustHaveAuthorize()
    {
        var controller = GatewayAssembly.GetTypes()
            .Single(t => t.Name == "VietQrController");

        // VietQrController generates public VietQR image URLs (img.vietqr.io) — no tenant data accessed.
        // KhachLink is an anonymous customer-facing app and cannot provide a JWT.
        // Changed from [Authorize] to [AllowAnonymous] per Bug 2 fix (2026-07-15).
        Assert.True(HasClassLevelAllowAnonymous(controller),
            "VietQrController must have [AllowAnonymous] — KhachLink is anonymous customer app.");
    }

    [Fact(DisplayName = "W12-G6: VoiceCommandController must have class-level [Authorize]")]
    public void VoiceCommandController_MustHaveAuthorize()
    {
        var controller = GatewayAssembly.GetTypes()
            .Single(t => t.Name.StartsWith("VoiceCommandController", StringComparison.Ordinal));

        Assert.True(HasClassLevelAuthorize(controller),
            "VoiceCommandController is missing [Authorize] at class level — Wave 12 fix required.");
    }

    [Fact(DisplayName = "W12-G7: All Gateway controllers must have class-level [Authorize] (except WebhookController)")]
    public void AllGatewayControllers_ExceptWebhook_MustHaveClassLevelAuthorize()
    {
        // Excluded: WebhookController uses [AllowAnonymous] on specific methods intentionally (external provider callbacks)
        // Excluded: CampaignsController and PublicOrdersController use [AllowAnonymous] for public guest access (Wave 16)
        // Excluded: Wave 17 customer-facing controllers use [AllowAnonymous] with X-Customer-Token header auth
        var exemptControllers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "WebhookController",
            "CampaignsController",
            "PublicOrdersController",
            // Wave 17: Customer retention endpoints (OTP, Loyalty, Orders, Stores, Notifications)
            "CustomersController",
            "LoyaltyController",
            "CustomerOrdersController",
            // ShopsController removed 2026-07-21 — replaced by TenantStoreController (public Store Finder)
            "TenantStoreController",
            "NotificationsController",
            // Tiered Auth Phase 2: Customer identity upgrade endpoints (X-Customer-Token header auth)
            "CustomerIdentityController",
            // Wave 4: Platform-level SystemAdmin endpoint — method-level [Authorize(Policy="SystemAdmin")] with Bearer scheme
            "TenantOnboardingController",
            // Phase 2 (Multi-VPS Checkout): Platform-level SystemAdmin endpoint — method-level [Authorize(Policy="SystemAdmin")] with Bearer scheme
            "ShopInstancesController",
            // Edge-Cell S2-9 (2026-12-06): Platform-level SystemAdmin endpoint — method-level
            // [Authorize(Policy="SystemAdmin")] with Bearer scheme (same pattern as ShopInstancesController)
            "CellsController",
            // Bug 2 fix (2026-07-15): VietQrController generates public VietQR URLs — KhachLink is anonymous customer app
            "VietQrController",
            // Phase 6: CatalogController is public [AllowAnonymous] — KhachLink Home.razor is anonymous customer app
            "CatalogController",
            // Loyalty-B: RedemptionController is customer-facing (X-Customer-Token header auth, like LoyaltyController)
            "RedemptionController",
            // Loyalty-C WS-B/C: Customer profile + missions endpoints (X-Customer-Token header auth)
            "CustomerProfileController",
            "MissionsController",
            // Profile Contextual UX v2: customer context aggregation + card dismiss —
            // [AllowAnonymous] + X-Customer-Token header auth (same Wave 17 pattern)
            "CustomerContextController",
            // "Cửa hàng của tôi" (2026-11-28): CustomerStoresController — customer-facing
            // my-stores (X-Customer-Token → my-identity validated, X-Customer-Device-Id
            // guest fallback — same Wave 17 pattern as CustomerOrdersController)
            "CustomerStoresController",
            // CC-S0-T3 (Sprint 0.5): DeviceRegistrationController — customer-facing (X-Customer-Token header auth, validated via ShopERP /me forward)
            "DeviceRegistrationController",
            // CC-S1-T1/T2 (Sprint 1): CommunityController — shipper-facing (X-Customer-Token header auth + CommunityRole check)
            "CommunityController",
            // CC-S6 (Sprint 6): Platform-level SystemAdmin endpoints — method-level [Authorize(Policy="SystemAdmin")] with Bearer scheme
            "CommunityAdminController",
            "FraudFlagController",
            // CC-S9: DeviceRegistrationAdminController — method-level [Authorize(Policy="SystemAdmin")] with Bearer scheme
            "DeviceRegistrationAdminController",
            // GTM Drill Machine W2: TenantRegistrationController — class-level [Authorize(Policy="SystemAdmin")] (admin endpoints),
            // POST submit endpoint is [AllowAnonymous] + rate-limited (merchant submits registration)
            "TenantRegistrationController",
            // CC-S6-T5: Collaborator verification — admin endpoints use method-level [Authorize(Policy="SystemAdmin")],
            // collaborator endpoints use X-Customer-Token header auth (like CommunityController)
            "CollaboratorVerificationController",
            // Loyalty Consistency Fix Phase 0: Internal service-to-service API — uses custom [InternalApiKey]
            // attribute (IAsyncAuthorizationFilter validating X-Internal-Api-Key header), not JWT/Cookie auth.
            "InternalLoyaltyController",
            // ATRS-3 (2026-11-15): internal token-version endpoints — [InternalApiKey] auth (same pattern)
            "TokenVersionInternalController",
            // VALCN v2.0 Phase 3 + Phase 7: Internal service-to-service APIs — [InternalApiKey] auth (same pattern as InternalLoyaltyController)
            "LoyaltyBudgetController",
            "NetworkDashboardController",
            // PR1B (VanAn Priority): internal cross-tenant shared-profile enforcement surface —
            // [AllowAnonymous] + [InternalApiKey] (X-Internal-Api-Key, fail-closed 401/503),
            // same pattern as NetworkDashboardController. Never public-anonymous.
            "PrioritySharedProfileController",
            // KhachLink Multi-Profile R1: Platform-level SystemAdmin CRUD (method-level [Authorize(Policy="SystemAdmin")] with Bearer scheme)
            // + public anonymous GetByDomain endpoint for KhachLink runtime (feature-flagged)
            "KhachLinkInstanceController",
            // Crawl-to-Onboard Phase 6: ImageUploadController — anonymous Cloudinary upload from KhachLink WASM
            // (rate-limited via image-upload policy: 10/hour/IP). No tenant data accessed.
            "ImageUploadController",
            // GTM Drill Machine W1: GrowthController — anonymous Merchant Audit for Directory landing
            // /kiem-tra-cua-hang (rate-limited via growth-audit policy: 10/hour/IP, XFF-forwarded client IP).
            // Returns public directory presence data only — M3: Pending tenants expose name/slug only, no phone.
            "GrowthController",
            // Realtime Platform P3: RealtimeController — customer/guest/staff-facing realtime surface.
            // Authenticates through IRealtimeTokenValidator (X-Customer-Token / customerToken query,
            // X-Customer-Device-Id / customerDeviceId query for guests, Bearer staff JWT) and authorizes
            // each subject via the module's IRealtimeParticipantAuthorizer (default deny → 403).
            // Class-level [Authorize] cannot be used: guests authenticate with a device guid, so the
            // cookie/JWT pipeline would reject them before the endpoint runs.
            "RealtimeController",
            // Membership Infrastructure (2026-09-29): membership controllers — mixed auth (like CommunityController):
            // applicant endpoints use X-Customer-Token header auth (validated via ShopERP /me forward),
            // HTX review endpoints use method-level [Authorize(Policy="HtxMembershipOfficer")] (Owner of HTX tenant JWT).
            // Class-level [Authorize] cannot be used: anonymous customer-token endpoints + public member status verify
            // (SRS §22 — QR scan) must bypass the cookie/JWT pipeline.
            "MembershipApplicationsController",
            "MembersController",
            "MembershipProfileController",
            // Booking P4.1 (SRS §25): PublicBookingController is the anonymous customer booking
            // surface (KhachLink WASM) — public endpoints are [AllowAnonymous] + rate-limited
            // ("booking-public" policy). TenantBookingController keeps class-level [Authorize].
            "PublicBookingController",
            // Metering P-task (task_p4 hook a): PublicMeteringController is the anonymous
            // usage-ingest surface for client-rendered apps (sendBeacon store.visit) —
            // [AllowAnonymous] + rate-limited ("public-metering" policy, 60 req/min/IP)
            // + server-side whitelist validation. Same pattern as PublicBookingController.
            "PublicMeteringController",
            // Task AI-P4 (SRS v1.1 §6.1): PublicTenantAiController is the anonymous storefront
            // AI chat surface — [AllowAnonymous] + rate-limited ("tenant-ai-public" policy,
            // 60 req/min/IP + 20 msg/session/giờ cap) + server-side tenant resolution (T6).
            // Same pattern as PublicBookingController.
            "PublicTenantAiController",
            // UNIVERSAL AI ASSISTANT W1 (2026-11-22): PublicAssistantLinkController is the
            // anonymous hosted-AI-Link surface (/a/{slug}) — [AllowAnonymous] + rate-limited
            // ("tenant-ai-public" policy) + server-side slug→tenant resolution (client never
            // sends tenantId). Same pattern as PublicTenantAiController.
            "PublicAssistantLinkController",
            // Task P13 (2026-11-20): PublicTopupController — anonymous storefront top-up
            // surface (suspended KhachLink page) — [AllowAnonymous] + "public-metering"
            // rate-limit (60 req/min/IP) + low-wallet guard + metering-side pending/hourly
            // caps. Same pattern as PublicMeteringController.
            "PublicTopupController",
            // Entry Points Retention W2-1 (2026-11-14): CooperativesController — anonymous
            // public cooperative directory for hoptacxa portal ([AllowAnonymous] +
            // "cooperatives-public" rate-limit policy). Read-only, no PII.
            "CooperativesController",
            // Self-Serve Onboarding (2026-11-09): MerchantSignupController — public merchant
            // signup surface ([AllowAnonymous] + "merchant-signup"/"signup-otp"/"signup-status"
            // rate-limit policies + Turnstile + honeypot + master flag). OTP stubs 501 (P4).
            // Same pattern as TenantRegistrationController submit endpoint.
            "MerchantSignupController",
            // DV-1 (2026-12-10): IdentityDocumentsController — customer vault endpoints use
            // X-Customer-Token header auth (validated via ShopERP /me forward); review endpoints
            // use method-level [Authorize(Policy="SystemAdmin")]. Class-level [Authorize] cannot
            // be used: anonymous customer-token endpoints must bypass the cookie/JWT pipeline
            // (same pattern as MembershipApplicationsController).
            "IdentityDocumentsController",
            // PR1A (VanAn Priority): consent/sharing customer endpoints use X-Customer-Token
            // header auth (validated via ShopERP /me forward). Class-level [Authorize] cannot
            // be used because that customer-token pipeline must bypass cookie/JWT auth, exactly
            // like IdentityDocumentsController. Controllers still validate the token before service access.
            "PriorityConsentsController",
            "PrioritySharingController",
            // PR1D (VanAn Priority): onboarding endpoints — same X-Customer-Token pattern as PR1A.
            "PriorityOnboardingController",
            // PR1C (VanAn Priority): privacy-rights customer endpoints (/api/v1/priority/privacy/*)
            // use X-Customer-Token header auth (validated via ShopERP /me forward) — same pattern
            // as PriorityConsentsController. Token is validated before every service access.
            "PriorityPrivacyController",
            // PR1C (VanAn Priority): internal ops endpoints (/api/internal/priority/privacy/*)
            // use [InternalApiKey] (X-Internal-Api-Key header) — same pattern as
            // InternalLoyaltyController / PrioritySharedProfileController. Never public-anonymous.
            "PriorityPrivacyInternalController",
            // PR2A (VanAn Priority): check-in/check-out/active-session endpoints —
            // [AllowAnonymous] + X-Customer-Token header auth (same Wave 17 pattern as
            // PriorityOnboardingController). Token validated before every service access.
            "PriorityCheckInController",
            // PR2C (VanAn Priority): hub experience + presentation-pass endpoints —
            // [AllowAnonymous] + X-Customer-Token header auth via CustomerTokenValidationHelper
            // (same pattern as PriorityCheckInController). Token validated before every service access.
            "PriorityExperienceController",
            // PR3B (VanAn Priority): membership/subscription customer endpoints
            // (/api/v1/priority/membership/*) — X-Customer-Token header auth validated via
            // ShopERP /me forward; customerId never from body/path. Same pattern as
            // PriorityConsentsController.
            "PriorityMembershipController",
            // PR4A (VanAn Priority): concierge call grants — customer intents use
            // X-Customer-Token header auth; staff-intents use method-level [Authorize]
            // (ShopERP staff JWT). Same mixed-auth pattern as IdentityDocumentsController.
            "PriorityConciergeCallsController",
            // PR4B (VanAn Priority): internal consent-check endpoints
            // (/api/internal/priority/consents/*) — [AllowAnonymous] + [InternalApiKey]
            // (X-Internal-Api-Key header) service-to-service only. Same pattern as
            // PriorityPrivacyInternalController. Never public-anonymous.
            "InternalPriorityConsentController",
            // Self-Serve Onboarding (2026-11-09): PlatformOnboardingFlagsController — GET is
            // public ([AllowAnonymous], Directory SSR + KhachLink đọc entry-point toggles);
            // PUT is method-level [Authorize(Policy="SystemAdmin")]. Same mixed-auth pattern
            // as MembershipApplicationsController.
            "PlatformOnboardingFlagsController",
            // Onboarding P6 (2026-11-11): OcrAssistController — anonymous OCR cloud-assist
            // surface ([AllowAnonymous] + "ocr-assist" rate-limit 20/h/IP + request size limit
            // + ImageUrl host allowlist chống SSRF — không log PII ảnh). Same pattern as
            // PublicBookingController.
            "OcrAssistController",
            // Interaction Ecosystem I3 (2026-11-29): ConciergeController — anonymous platform
            // concierge surface (cross-tenant "find me X") — [AllowAnonymous] +
            // "concierge-public" rate-limit (identity partition) + per-session cap +
            // platform pseudo-tenant ctx (T-I12). Same pattern as PublicTenantAiController.
            "ConciergeController",
            // Interaction Ecosystem I4.5 (2026-11-29): PublicSearchController — anonymous
            // cross-tenant offering search (read-only, no PII) — [AllowAnonymous] +
            // "realtime-public" rate-limit (identity partition). Same pattern as ConciergeController.
            "PublicSearchController",
            // CAFE TAKE-AWAY W4 (FR-PM1): CustomerPreferenceForwardController — customer-facing
            // preference memory forward → ShopERP (X-Customer-Token / X-Customer-Device-Id
            // header auth forwarded downstream). Same Wave 17 pattern as CustomerContextController.
            "CustomerPreferenceForwardController",
            // Client error ingest (2026-12-04): anonymous JS/Blazor error reports →
            // AuditLog SecurityEvent. Sanitized + throttled 10/min/IP in-memory.
            "ClientErrorsController",
            // CEE CE-2.3 (2026-12-21): MemberStatementController — member-facing statement/transactions
            // trên KhachLink (X-Customer-Token header auth validated via ShopERP /me forward +
            // IDOR-safe customerId→member ownership check in service). Same pattern as MembersController.
            "MemberStatementController",
            // A3 Phase B (2026-12-08): PaymentsWebhookController — Tingee server-to-server
            // webhook. Auth = HMAC-SHA512 x-signature verify trong PaymentGatewayService
            // (platform secret env); idempotent (Provider,ProviderOrderRef) unique; mọi
            // endpoint [AllowAnonymous] theo webhook convention. Same pattern as WebhookController.
            "PaymentsWebhookController",
            // PR4B (VanAn Priority): InternalPriorityConsentController — internal
            // service-to-service surface ([AllowAnonymous] + [InternalApiKey] shared-secret
            // header, ShopERP→Gateway only). Same pattern as webhook/internal controllers.
            "InternalPriorityConsentController",
            // PR6D: InternalPriorityOnboardingController — internal api-key pattern giống Consent (class-level
            // [AllowAnonymous] + [InternalApiKey]); ShopERP proxy qua Owner/Staff authorize phía ngoài
            "InternalPriorityOnboardingController",
            // PR7B: InternalPriorityPlansController — tenant silo plan CRUD, internal api-key pattern
            // giống Onboarding (class-level [AllowAnonymous] + [InternalApiKey]); ShopERP validate
            // owner role phía ngoài rồi forward kèm shared-secret header.
            "InternalPriorityPlansController",
            // PR6F: PriorityGiftController — customer-facing X-Customer-Token header auth (Wave 17 pattern,
            // validate thủ công qua CustomerTokenValidationHelper giống LoyaltyController/RedemptionController)
            "PriorityGiftController",
            // PR4A (VanAn Priority): PriorityConciergeCallsController — customer intents via
            // X-Customer-Token (customerId server-side, never body) + staff via ShopERP-issued
            // JWT validated in-service; "priority-write" rate-limit. Same pattern as
            // PriorityCheckInController.
            "PriorityConciergeCallsController",
            // PR3B (VanAn Priority): PriorityMembershipController — customer-facing membership
            // display/purchase via X-Customer-Token boundary (validated per request, IDOR-safe
            // in service). Same pattern as MemberStatementController.
            "PriorityMembershipController"
        };

        var controllers = GetControllers(GatewayAssembly)
            .Where(t => !exemptControllers.Contains(t.Name))
            .ToList();

        var unprotected = controllers
            .Where(t => !HasClassLevelAuthorize(t))
            .Select(t => t.Name)
            .ToList();

        Assert.True(unprotected.Count == 0,
            $"The following Gateway controllers are missing class-level [Authorize]: {string.Join(", ", unprotected)}");
    }

    // ── ShopERP Authorization Tests ───────────────────────────────────────────────────────

    private static Assembly ShopErpAssembly =>
        AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => a.GetName().Name == "VanAn.ShopERP")
        ?? Assembly.Load("VanAn.ShopERP");

    // W12-S1 test removed 2026-07-21 — ShopsController deleted (Shop entity removed).
    // Shop write operations no longer exist; tenant management is handled by TenantsController (SystemAdmin-gated).

    [Fact(DisplayName = "W12-S2: OrderWorkflowController TransitionStatus must NOT be [AllowAnonymous]")]
    public void OrderWorkflowController_TransitionStatus_MustNotBeAllowAnonymous()
    {
        var controller = ShopErpAssembly.GetTypes()
            .Single(t => t.Name == "OrderWorkflowController");

        var transitionMethod = GetActionMethods(controller)
            .SingleOrDefault(m => m.Name == "TransitionStatus"
                                  || m.GetCustomAttribute<HttpPutAttribute>() != null);

        Assert.NotNull(transitionMethod);
        Assert.False(IsAllowAnonymous(transitionMethod),
            "OrderWorkflowController.TransitionStatus (PUT) must not be [AllowAnonymous] — Wave 12 fix required.");
    }

    [Fact(DisplayName = "W12-S3: All ShopERP controllers must have class-level or all-method-level [Authorize] (except DevLoginController)")]
    public void AllShopErpControllers_MustHaveAuthCoverage()
    {
        // Excluded:
        // - DevLoginController: dev-only, guarded in Program.cs by environment check
        // - Wave 17: Customer retention endpoints use [AllowAnonymous] with X-Customer-Token header auth
        var exemptControllers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "DevLoginController",
            // Wave 17: Customer retention endpoints (OTP, Loyalty, Orders, Notifications)
            "CustomerIdentityController",
            "CustomerOrdersController",
            "LoyaltyController",
            "NotificationsController"
        };

        var controllers = GetControllers(ShopErpAssembly)
            .Where(t => !exemptControllers.Contains(t.Name))
            .ToList();

        var fullyUnprotected = new List<string>();

        foreach (var controller in controllers)
        {
            bool classLevelAuth = HasClassLevelAuthorize(controller);
            if (classLevelAuth) continue; // protected at class level
            if (HasClassLevelAllowAnonymous(controller)) continue; // explicitly public at class level (e.g., SocialAuthController)

            // Check all action methods have at least one [Authorize] or the class has it
            var actions = GetActionMethods(controller).ToList();
            if (actions.Count == 0) continue; // no actions = skip

            bool allMethodsHaveAuth = actions.All(m => HasMethodLevelAuth(m) || IsAllowAnonymous(m));
            if (!allMethodsHaveAuth)
            {
                var unprotectedMethods = actions
                    .Where(m => !HasMethodLevelAuth(m) && !IsAllowAnonymous(m))
                    .Select(m => m.Name);
                fullyUnprotected.Add($"{controller.Name}.[{string.Join(",", unprotectedMethods)}]");
            }
        }

        Assert.True(fullyUnprotected.Count == 0,
            $"The following ShopERP controller actions have neither [Authorize] nor [AllowAnonymous]: {string.Join("; ", fullyUnprotected)}");
    }
}
