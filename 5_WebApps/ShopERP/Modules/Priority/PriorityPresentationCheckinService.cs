using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.ShopERP.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Services;

namespace VanAn.ShopERP.Modules.Priority;

/// <summary>PR2C §3.5: kết quả staff scan-checkin — contract nội bộ cho controller/panel.</summary>
public enum PresentationCheckinStatus
{
    Success = 0,
    Deduped = 1,
    InvalidPass = 2,
    ExpiredPass = 3,
    TenantMismatch = 4,
    FeatureDisabled = 5,
    RateLimited = 6
}

/// <summary>Staff response — masked display + session fields; KHÔNG customerId/fullName/phone.</summary>
public sealed record PresentationCheckinResult(
    PresentationCheckinStatus Status,
    Guid? SessionId,
    string? CustomerDisplayNameMasked,
    string? CheckInMethod,
    string? SessionStatus,
    bool Deduped,
    DateTime? SessionExpiresAtUtc,
    string? ErrorCode);

/// <summary>
/// PR2C §3.5: staff presentation-checkin — validate pass (120s capability), tạo session
/// qua PR2A <see cref="IPriorityVisitSessionService"/> (method Qr, idempotency
/// "priority-pass:{nonce}" → scan lặp deduped), masked display, audit outbox.
/// Gate: tenant Priority_Enabled → staff rate-limit (30/min, anti brute-force) →
/// pass validate → tenant match → session. Không recheck eligibility lúc scan — pass
/// chỉ sống ≤120s sau khi Gateway đã enforce consent (card §3.5 OQ-9).
/// </summary>
public interface IPriorityPresentationCheckinService
{
    Task<PresentationCheckinResult> CheckInAsync(
        Guid tenantId, Guid staffUserId, string? qrPayload, CancellationToken ct);
}

public sealed class PriorityPresentationCheckinService(
    IPriorityPresentationPassService passService,
    IPriorityVisitSessionService sessions,
    IPriorityPassRateLimiter rateLimiter,
    IShopFeatureSettingsService features,
    IOutboxRepository outbox,
    ShopERPDbContext db,
    ILogger<PriorityPresentationCheckinService> logger) : IPriorityPresentationCheckinService
{
    private const int StaffScanLimitPerMinute = 30;
    private static readonly JsonSerializerOptions PayloadJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public async Task<PresentationCheckinResult> CheckInAsync(
        Guid tenantId, Guid staffUserId, string? qrPayload, CancellationToken ct)
    {
        if (tenantId == Guid.Empty || staffUserId == Guid.Empty)
            return Deny(PresentationCheckinStatus.InvalidPass, "INVALID_PASS");

        // Gate 1 — tenant feature flag (kill-switch).
        if (!await SafeFlagAsync(tenantId, ct))
            return Deny(PresentationCheckinStatus.FeatureDisabled, "FEATURE_DISABLED");

        // Gate 2 — staff+tenant rate guard (anti brute-force; count cả payload hỏng).
        if (!rateLimiter.TryAcquire(
                $"staff:{staffUserId}:t{tenantId}", StaffScanLimitPerMinute, TimeSpan.FromMinutes(1)))
        {
            return Deny(PresentationCheckinStatus.RateLimited, "RATE_LIMITED");
        }

        // Gate 3 — validate protected pass (fail chung).
        var validation = passService.Validate(qrPayload);
        if (validation.Result == PriorityPassValidation.Invalid || validation.Claims is null)
            return Deny(PresentationCheckinStatus.InvalidPass, "INVALID_PASS");
        if (validation.Result == PriorityPassValidation.Expired)
            return Deny(PresentationCheckinStatus.ExpiredPass, "PASS_EXPIRED");

        var claims = validation.Claims;

        // Gate 4 — tenant isolation: pass mint cho tenant khác → deny.
        if (claims.TenantId != tenantId)
            return Deny(PresentationCheckinStatus.TenantMismatch, "TENANT_MISMATCH");

        // Session qua PR2A service — Qr method + pass-nonce idempotency.
        var result = await sessions.CheckInAsync(new PriorityCheckInCommand(
            tenantId,
            claims.CustomerId,
            PriorityCheckInMethod.Qr,
            IdempotencyKey: $"priority-pass:{claims.Nonce}",
            UtcNow: DateTime.UtcNow), ct);

        var masked = await ResolveMaskedNameAsync(tenantId, claims.CustomerId, ct);
        await EnqueueAuditAsync(tenantId, staffUserId, result.SessionId, claims.Nonce, ct);
        await db.SaveChangesAsync(ct);

        return new PresentationCheckinResult(
            result.Existing ? PresentationCheckinStatus.Deduped : PresentationCheckinStatus.Success,
            result.SessionId,
            masked,
            PriorityCheckInMethod.Qr.ToString(),
            result.Status.ToString(),
            result.Existing,
            result.ExpiresAt,
            null);
    }

    private static PresentationCheckinResult Deny(PresentationCheckinStatus s, string code)
        => new(s, null, null, null, null, false, null, code);

    private async Task<bool> SafeFlagAsync(Guid tenantId, CancellationToken ct)
    {
        try
        {
            return await features.IsEnabledAsync(
                tenantId, nameof(ShopFeatureSettingsDto.Priority_Enabled), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Presentation checkin: flag check failed tenant={TenantId}", tenantId);
            return false;
        }
    }

    /// <summary>
    /// Masked display (§3.5): preferred name hợp lệ (INV-01) → ưu tiên; không thì
    /// first token của FullName; mask = chữ cái đầu + "***". Không customer row → generic.
    /// </summary>
    private async Task<string> ResolveMaskedNameAsync(Guid tenantId, Guid customerId, CancellationToken ct)
    {
        try
        {
            var customer = await db.Customers
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.TenantId == new TenantId(tenantId) && c.Id == customerId, ct);
            if (customer is null)
                return "K***";

            var display = customer.CanDisplayPreferredName && !string.IsNullOrWhiteSpace(customer.PreferredName)
                ? customer.PreferredName
                : customer.FullName?.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            return Mask(display);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Presentation checkin: masked-name lookup failed");
            return "K***";
        }
    }

    private static string Mask(string? name)
        => string.IsNullOrWhiteSpace(name) ? "K***" : char.ToUpperInvariant(name.Trim()[0]) + "***";

    /// <summary>Audit scan — nonce hash (không token/full nonce), staffUserId, sessionId.</summary>
    private async Task EnqueueAuditAsync(
        Guid tenantId, Guid staffUserId, Guid sessionId, Guid nonce, CancellationToken ct)
    {
        var nonceHash = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(nonce.ToString("N"))))[..16];
        await outbox.EnqueueAsync(new OutboxEvent(
            new TenantId(tenantId), new ElectronicInvoiceId(Guid.Empty),
            EventTypes.PriorityPresentationPassScanned,
            JsonSerializer.Serialize(new
            {
                eventId = Guid.NewGuid(),
                tenantId,
                staffUserId,
                sessionId,
                passNonceHash = nonceHash,
                occurredAtUtc = DateTime.UtcNow,
                correlationId = sessionId
            }, PayloadJson),
            correlationId: sessionId), ct);
    }
}
