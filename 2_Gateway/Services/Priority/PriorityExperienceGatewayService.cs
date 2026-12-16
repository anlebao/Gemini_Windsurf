using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Services;

namespace VanAn.Gateway.Services.Priority;

/// <summary>PR2C §3.3/§4.2: experience response — KHÔNG chứa CustomerId/PII (AC: T10).</summary>
public sealed record PriorityExperienceResult
{
    public bool IsPriority { get; init; }
    public bool PriorityMode { get; init; }
    /// <summary>"PriorityPremium" | "None" — PriorityMode=true alone drives elevation (C3).</summary>
    public string Elevation { get; init; } = "None";
    public PriorityCapabilitiesResult Capabilities { get; init; } = new();
    /// <summary>Fail-open — null khi downstream lỗi/không session (display only).</summary>
    public PriorityActiveSessionResult? ActiveSession { get; init; }
}

public sealed record PriorityCapabilitiesResult
{
    public bool CanUsePriorityHub { get; init; }
    public bool CanGeneratePresentationPass { get; init; }
    public bool CanUseConcierge { get; init; }
}

public sealed record PriorityActiveSessionResult
{
    public Guid SessionId { get; init; }
    public Guid TenantId { get; init; }
    public string Status { get; init; } = string.Empty;
    public string CheckInMethod { get; init; } = string.Empty;
    public DateTime CheckedInAtUtc { get; init; }
    public DateTime ExpiresAtUtc { get; init; }
}

public interface IPriorityExperienceGatewayService
{
    /// <summary>Resolve membership elevation + capabilities + active session (fail-open).</summary>
    Task<PriorityExperienceResult> GetExperienceAsync(Guid customerId, Guid? tenantId, CancellationToken ct);
}

/// <summary>
/// PR2C §4.2: server-driven elevation — source of truth là Customer.PriorityEnabled/
/// PriorityMode (PR1D canonical flags, KHÔNG duplicate). Tenant Priority_Enabled chỉ gate
/// per-tenant actions (pass/concierge), không ảnh hưởng membership visual toàn cục.
/// Active session đọc qua ShopERP (multi-VPS routing ở IPrioritySessionGatewayService) —
/// fail-open: downstream lỗi → activeSession=null, eligibility vẫn trả (display fail-open,
/// action fail-closed ở write endpoints).
/// </summary>
public sealed class PriorityExperienceGatewayService(
    VanAnDbContext db,
    IPrioritySessionGatewayService sessions,
    IShopFeatureSettingsService features,
    ILogger<PriorityExperienceGatewayService> logger) : IPriorityExperienceGatewayService
{
    private static readonly JsonSerializerOptions WireJson = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public async Task<PriorityExperienceResult> GetExperienceAsync(
        Guid customerId, Guid? tenantId, CancellationToken ct)
    {
        // Canonical flags từ PR1D — không tạo flag mới.
        var customer = await db.Customers
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.Id == customerId)
            .Select(c => new { c.PriorityEnabled, c.PriorityMode })
            .FirstOrDefaultAsync(ct);

        var eligible = customer is { PriorityEnabled: true, PriorityMode: true };

        var tenantFlagOn = tenantId is { } tid && tid != Guid.Empty
            && await SafeFlagAsync(tid, ct);

        var active = eligible && tenantId is { } atid && atid != Guid.Empty
            ? await TryLoadActiveAsync(atid, customerId, ct)
            : null;

        return new PriorityExperienceResult
        {
            IsPriority = eligible,
            PriorityMode = customer?.PriorityMode == true,
            Elevation = eligible ? "PriorityPremium" : "None",
            Capabilities = new PriorityCapabilitiesResult
            {
                CanUsePriorityHub = eligible,
                CanGeneratePresentationPass = eligible && tenantFlagOn,
                CanUseConcierge = eligible && tenantFlagOn
            },
            ActiveSession = active
        };
    }

    private async Task<bool> SafeFlagAsync(Guid tenantId, CancellationToken ct)
    {
        try
        {
            return await features.IsEnabledAsync(
                tenantId, nameof(ShopFeatureSettingsDto.Priority_Enabled), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Priority experience: feature flag check failed tenant={TenantId}", tenantId);
            return false; // fail-closed cho action capability
        }
    }

    /// <summary>Fail-open active session — lỗi downstream/timeout → null, KHÔNG propagate.</summary>
    private async Task<PriorityActiveSessionResult?> TryLoadActiveAsync(
        Guid tenantId, Guid customerId, CancellationToken ct)
    {
        try
        {
            using var resp = await sessions.ForwardGetActiveAsync(tenantId, customerId, ct);
            if (!resp.IsSuccessStatusCode)
                return null;
            var wire = await resp.Content.ReadFromJsonAsync<ActiveSessionEnvelope>(WireJson, ct);
            var a = wire?.Active;
            if (a is null || a.TenantId != tenantId)
                return null;
            return new PriorityActiveSessionResult
            {
                SessionId = a.SessionId,
                TenantId = a.TenantId,
                Status = a.Status ?? string.Empty,
                CheckInMethod = a.CheckInMethod ?? string.Empty,
                CheckedInAtUtc = a.CheckedInAt,
                ExpiresAtUtc = a.ExpiresAt
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex,
                "Priority experience: active session read failed tenant={TenantId} (fail-open)",
                tenantId);
            return null;
        }
    }

    private sealed class ActiveSessionEnvelope
    {
        public ActiveSessionWire? Active { get; set; }
    }

    private sealed class ActiveSessionWire
    {
        public Guid SessionId { get; set; }
        public Guid TenantId { get; set; }
        public string? Status { get; set; }
        public string? CheckInMethod { get; set; }
        public DateTime CheckedInAt { get; set; }
        public DateTime ExpiresAt { get; set; }
    }
}
