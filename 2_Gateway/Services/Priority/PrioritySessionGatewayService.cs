using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Priority;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Services;

namespace VanAn.Gateway.Services.Priority;

/// <summary>PR2A §4.3: eligibility gate result — server-internal diagnostics only.</summary>
public enum PriorityEligibility
{
    Allowed = 0,
    TenantNotFound = 1,
    FeatureDisabled = 2,
    CustomerNotFound = 3,
    NotOptedIn = 4,
    ConsentDenied = 5,
    Unavailable = 6
}

/// <summary>Gateway → ShopERP internal check-in forward body (camelCase on the wire).</summary>
public sealed record InternalCheckInForward(
    Guid TenantId,
    Guid CustomerId,
    string Method,
    Guid? BookingId = null,
    string? IdempotencyKey = null,
    string? DeviceId = null,
    string? Source = null);

/// <summary>Gateway → ShopERP internal check-out forward body.</summary>
public sealed record InternalCheckOutForward(
    Guid TenantId,
    Guid SessionId,
    Guid CustomerId);

/// <summary>
/// PR2A §4.3/§4.5: orchestration Gateway-side cho priority check-in.
/// - Gate: tenant tồn tại+active → `Priority_Enabled` (PR1D feature settings) →
///   `Customer.PriorityEnabled && PriorityMode` → consent `Presence` (PR1A service —
///   fail-closed). Grant per-tenant KHÔNG áp cho check-in: presence data được TẠO
///   bởi chính customer, không phải tenant đọc shared profile (grant = access rule
///   cho read path PR2B).
/// - Routing multi-VPS: `Tenant.ShopInstanceId → IShopInstanceService.GetByIdAsync
///   → ShopInstance.BaseUrl` (pattern ProductsController); fallback named client
///   `shoperp` khi tenant chưa gán instance (single-instance pilot, A12/OQ-5).
/// - Auth downstream: X-Internal-Api-Key = InternalLoyalty:ApiKey.
/// </summary>
public interface IPrioritySessionGatewayService
{
    Task<PriorityEligibility> EvaluateEligibilityAsync(Guid tenantId, Guid customerId, CancellationToken ct);
    Task<HttpResponseMessage> ForwardCheckInAsync(Guid tenantId, InternalCheckInForward forward, CancellationToken ct);
    Task<HttpResponseMessage> ForwardCheckOutAsync(Guid tenantId, InternalCheckOutForward forward, CancellationToken ct);
    Task<HttpResponseMessage> ForwardGetActiveAsync(Guid tenantId, Guid customerId, CancellationToken ct);

    /// <summary>PR2C §3.5: forward mint presentation-pass tới ShopERP internal endpoint.</summary>
    Task<HttpResponseMessage> ForwardCreatePresentationPassAsync(Guid tenantId, Guid customerId, CancellationToken ct);

    /// <summary>PR4A: forward concierge route resolve — session validate + staff target.</summary>
    Task<HttpResponseMessage> ForwardConciergeRouteAsync(
        Guid tenantId, Guid sessionId, Guid? customerId, Guid? staffUserId, int escalationLevel, CancellationToken ct);

    /// <summary>PR-B: forward tạo bootstrap token (find-or-create customer) tới ShopERP internal.</summary>
    Task<HttpResponseMessage> ForwardCreateBootstrapAsync(
        Guid tenantId, Guid staffUserId, string customerPhone, string? displayName, string planCode, CancellationToken ct);

    /// <summary>PR-B: forward consume bootstrap token tới ShopERP public endpoint (routing cần tenant).</summary>
    Task<HttpResponseMessage> ForwardConsumeBootstrapAsync(Guid tenantId, string token, CancellationToken ct);

    /// <summary>Booking hook (§4.5): eligibility no-op khi fail; method Booking + idempotency booking-checkin:{id}.</summary>
    Task CheckInFromBookingAsync(TenantId tenantId, Guid bookingId, Guid customerId, CancellationToken ct, string? source = null);
}

public sealed class PrioritySessionGatewayService : IPrioritySessionGatewayService
{
    private static readonly JsonSerializerOptions WireJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly IHttpClientFactory _httpFactory;
    private readonly IShopInstanceService _shopInstances;
    private readonly VanAnDbContext _db;
    private readonly IConfiguration _config;
    private readonly ILogger<PrioritySessionGatewayService> _logger;
    private readonly IShopFeatureSettingsService? _features;
    private readonly IConsentService? _consents;
    private readonly VanAn.CoreHub.Services.Priority.IPriorityMechanismGate? _mechanismGate;

    public PrioritySessionGatewayService(
        IHttpClientFactory httpFactory,
        IShopInstanceService shopInstances,
        VanAnDbContext db,
        IConfiguration config,
        ILogger<PrioritySessionGatewayService> logger,
        IShopFeatureSettingsService? features = null,
        IConsentService? consents = null,
        VanAn.CoreHub.Services.Priority.IPriorityMechanismGate? mechanismGate = null)
    {
        _httpFactory = httpFactory;
        _shopInstances = shopInstances;
        _db = db;
        _config = config;
        _logger = logger;
        _features = features;
        _consents = consents;
        _mechanismGate = mechanismGate;
    }

    public async Task<PriorityEligibility> EvaluateEligibilityAsync(Guid tenantId, Guid customerId, CancellationToken ct)
    {
        if (tenantId == Guid.Empty || customerId == Guid.Empty)
            return tenantId == Guid.Empty ? PriorityEligibility.TenantNotFound : PriorityEligibility.CustomerNotFound;

        try
        {
            // Step 1 — tenant tồn tại + active.
            var tenant = await _db.Tenants
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(t => t.Id == new TenantId(tenantId))
                .Select(t => new { t.Status })
                .FirstOrDefaultAsync(ct);
            if (tenant is null || tenant.Status != TenantStatus.Active)
                return PriorityEligibility.TenantNotFound;

            // Step 2 — feature flag Priority_Enabled (PR1D; null service = misconfig → fail-closed).
            if (_features is null
                || !await _features.IsEnabledAsync(tenantId, nameof(ShopFeatureSettingsDto.Priority_Enabled), ct))
            {
                return PriorityEligibility.FeatureDisabled;
            }

            // Step 3 — customer flags (PR1D): opt-in + PriorityMode ON.
            var customer = await _db.Customers
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(c => c.Id == customerId)
                .Select(c => new { c.PriorityEnabled, c.PriorityMode })
                .FirstOrDefaultAsync(ct);
            if (customer is null)
                return PriorityEligibility.CustomerNotFound;
            if (customer.PriorityEnabled != true || customer.PriorityMode != true)
                return PriorityEligibility.NotOptedIn;

            // Step 4 — consent Presence (PR1A ledger check qua CoreHub service — PR1B card:
            // "không tự query CustomerConsent"; check-in TẠO presence, không đọc grant data).
            if (_consents is null)
                return PriorityEligibility.Unavailable;
            var consent = await _consents.CheckAsync(customerId, ConsentPurposeKind.Presence, tenantId, ct);
            if (!consent.Allowed)
            {
                // CONSENT_CHECK_ERROR và mọi mã lạ → infra fail → 503; deny rõ → 403.
                return consent.ReasonCode is "CONSENT_CHECK_ERROR"
                    ? PriorityEligibility.Unavailable
                    : PriorityEligibility.ConsentDenied;
            }

            return PriorityEligibility.Allowed;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex,
                "Priority eligibility check failed closed: tenant={TenantId} customer={CustomerId}",
                tenantId, customerId);
            return PriorityEligibility.Unavailable;
        }
    }

    public async Task<HttpResponseMessage> ForwardCheckInAsync(
        Guid tenantId, InternalCheckInForward forward, CancellationToken ct)
    {
        var (client, prefix) = await ResolveShopAsync(tenantId, ct);
        using var req = new HttpRequestMessage(HttpMethod.Post, prefix + "api/internal/priority/check-in");
        req.Headers.Add("X-Internal-Api-Key", InternalKey());
        req.Content = JsonContent.Create(forward, options: WireJson);
        return await client.SendAsync(req, ct);
    }

    public async Task<HttpResponseMessage> ForwardCheckOutAsync(
        Guid tenantId, InternalCheckOutForward forward, CancellationToken ct)
    {
        var (client, prefix) = await ResolveShopAsync(tenantId, ct);
        using var req = new HttpRequestMessage(HttpMethod.Post, prefix + "api/internal/priority/check-out");
        req.Headers.Add("X-Internal-Api-Key", InternalKey());
        req.Content = JsonContent.Create(forward, options: WireJson);
        return await client.SendAsync(req, ct);
    }

    public async Task<HttpResponseMessage> ForwardGetActiveAsync(
        Guid tenantId, Guid customerId, CancellationToken ct)
    {
        var (client, prefix) = await ResolveShopAsync(tenantId, ct);
        using var req = new HttpRequestMessage(HttpMethod.Get,
            prefix + $"api/internal/priority/sessions/active?tenantId={tenantId}&customerId={customerId}");
        req.Headers.Add("X-Internal-Api-Key", InternalKey());
        return await client.SendAsync(req, ct);
    }

    public async Task<HttpResponseMessage> ForwardCreatePresentationPassAsync(
        Guid tenantId, Guid customerId, CancellationToken ct)
    {
        var (client, prefix) = await ResolveShopAsync(tenantId, ct);
        using var req = new HttpRequestMessage(HttpMethod.Post, prefix + "api/internal/priority/presentation-pass");
        req.Headers.Add("X-Internal-Api-Key", InternalKey());
        req.Content = JsonContent.Create(new { tenantId, customerId }, options: WireJson);
        return await client.SendAsync(req, ct);
    }

    public async Task<HttpResponseMessage> ForwardConciergeRouteAsync(
        Guid tenantId, Guid sessionId, Guid? customerId, Guid? staffUserId, int escalationLevel, CancellationToken ct)
    {
        var (client, prefix) = await ResolveShopAsync(tenantId, ct);
        var direction = staffUserId is not null ? "staff" : "customer";
        var url = prefix + $"api/internal/priority/sessions/{sessionId}/concierge-route"
            + $"?tenantId={tenantId}&escalationLevel={escalationLevel}&direction={direction}"
            + (customerId is Guid c ? $"&customerId={c}" : string.Empty)
            + (staffUserId is Guid s ? $"&staffUserId={s}" : string.Empty);
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Add("X-Internal-Api-Key", InternalKey());
        return await client.SendAsync(req, ct);
    }

    public async Task<HttpResponseMessage> ForwardCreateBootstrapAsync(
        Guid tenantId, Guid staffUserId, string customerPhone, string? displayName, string planCode, CancellationToken ct)
    {
        var (client, prefix) = await ResolveShopAsync(tenantId, ct);
        using var req = new HttpRequestMessage(HttpMethod.Post, prefix + "api/internal/priority/bootstrap");
        req.Headers.Add("X-Internal-Api-Key", InternalKey());
        req.Content = JsonContent.Create(new
        {
            tenantId,
            staffUserId,
            customerPhone,
            displayName,
            planCode
        }, options: WireJson);
        return await client.SendAsync(req, ct);
    }

    public async Task<HttpResponseMessage> ForwardConsumeBootstrapAsync(
        Guid tenantId, string token, CancellationToken ct)
    {
        var (client, prefix) = await ResolveShopAsync(tenantId, ct);
        using var req = new HttpRequestMessage(HttpMethod.Post, prefix + "api/priority/bootstrap/consume");
        req.Content = JsonContent.Create(new { token }, options: WireJson);
        return await client.SendAsync(req, ct);
    }

    public async Task CheckInFromBookingAsync(TenantId tenantId, Guid bookingId, Guid customerId, CancellationToken ct, string? source = null)
    {
        // PR6B (SRS v2.1 D-TGL1): mechanism gate — global AND tenant OFF → no-op.
        if (_mechanismGate is not null
            && !await _mechanismGate.IsActiveAsync(PriorityMechanism.CheckinBooking, tenantId.Value, ct))
        {
            _logger.LogInformation(
                "Priority booking check-in skipped (mechanism disabled): tenant={TenantId} booking={BookingId}",
                tenantId.Value, bookingId);
            return;
        }

        // §4.5: eligibility fail → no-op (không lỗi, không gọi downstream).
        var eligibility = await EvaluateEligibilityAsync(tenantId.Value, customerId, ct);
        if (eligibility != PriorityEligibility.Allowed)
        {
            _logger.LogInformation(
                "Priority booking check-in skipped: tenant={TenantId} booking={BookingId} eligibility={Eligibility}",
                tenantId.Value, bookingId, eligibility);
            return;
        }

        var resp = await ForwardCheckInAsync(tenantId.Value, new InternalCheckInForward(
            tenantId.Value, customerId, "Booking",
            BookingId: bookingId,
            IdempotencyKey: $"booking-checkin:{bookingId}",
            DeviceId: null,
            Source: source ?? "booking"), ct);
        if (!resp.IsSuccessStatusCode)
        {
            _logger.LogWarning(
                "Priority booking check-in downstream non-success {Status}: tenant={TenantId} booking={BookingId}",
                (int)resp.StatusCode, tenantId.Value, bookingId);
        }
    }

    /// <summary>T32: route tới đúng ShopInstance.BaseUrl của tenant; fallback named client `shoperp`.</summary>
    private async Task<(HttpClient Client, string Prefix)> ResolveShopAsync(Guid tenantId, CancellationToken ct)
    {
        var tenant = await _db.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.Id == new TenantId(tenantId))
            .Select(t => new { t.ShopInstanceId })
            .FirstOrDefaultAsync(ct)
            ?? throw new KeyNotFoundException($"Tenant {tenantId} not found.");

        if (tenant.ShopInstanceId is Guid instanceId)
        {
            var instance = await _shopInstances.GetByIdAsync(instanceId, ct)
                ?? throw new InvalidOperationException($"ShopInstance {instanceId} for tenant {tenantId} not found.");
            return (_httpFactory.CreateClient(), instance.BaseUrl.TrimEnd('/') + "/");
        }

        // Same-instance pilot fallback (A12): named client có BaseAddress sẵn → path relative.
        return (_httpFactory.CreateClient("shoperp"), string.Empty);
    }

    private string InternalKey() => _config["InternalLoyalty:ApiKey"] ?? string.Empty;
}
