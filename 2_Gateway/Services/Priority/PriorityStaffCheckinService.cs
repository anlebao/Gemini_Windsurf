using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services.Priority;
using VanAn.Shared.Domain;

namespace VanAn.Gateway.Services.Priority;

/// <summary>
/// PR6E (SRS v2.1 CI-D): staff-initiated check-in tại quầy.
/// Double-gate: membership VIP hiệu lực AND eligibility đầy đủ (opt-in + consent Presence
/// + feature + mechanism CheckinStaffInitiated). Audit mọi attempt thành công
/// (staff user + timestamp — append-only PG). Rate-limit 30/phút/staff chống abuse.
/// PII: result không bao giờ leak customerId/fullName lên surface staff.
/// </summary>
public interface IPriorityStaffCheckinService
{
    Task<StaffCheckinResult> CheckInAsync(
        Guid tenantId, Guid staffUserId, string customerPhone,
        DateTime? nowUtc = null, CancellationToken ct = default);
}

public sealed record StaffCheckinResult(
    bool Success,
    string? Error,
    Guid? SessionId,
    bool AlreadyCheckedIn)
{
    public static StaffCheckinResult Fail(string error) => new(false, error, null, false);
}

/// <summary>Sliding-window rate limiter in-memory — 30 request/phút/staff (CI-D spec).</summary>
public sealed class StaffCheckinRateLimiter(int maxPerMinute = 30)
{
    private readonly ConcurrentDictionary<Guid, ConcurrentQueue<DateTime>> _windows = new();

    public bool TryAcquire(Guid staffUserId, DateTime nowUtc)
    {
        var q = _windows.GetOrAdd(staffUserId, _ => new ConcurrentQueue<DateTime>());
        var cutoff = nowUtc.AddMinutes(-1);
        while (q.TryPeek(out var oldest) && oldest < cutoff)
            q.TryDequeue(out _);
        if (q.Count >= maxPerMinute) return false;
        q.Enqueue(nowUtc);
        return true;
    }

    /// <summary>Test hook — reset state.</summary>
    public void Reset() => _windows.Clear();
}

public sealed class PriorityStaffCheckinService(
    IVanAnDbContext db,
    IPrioritySessionGatewayService sessions,
    IPriorityMechanismGate mechanismGate,
    StaffCheckinRateLimiter rateLimiter,
    ILogger<PriorityStaffCheckinService>? logger = null) : IPriorityStaffCheckinService
{
    public async Task<StaffCheckinResult> CheckInAsync(
        Guid tenantId, Guid staffUserId, string customerPhone,
        DateTime? nowUtc = null, CancellationToken ct = default)
    {
        var now = (nowUtc ?? DateTime.UtcNow).ToUniversalTime();

        if (!rateLimiter.TryAcquire(staffUserId, now))
            return StaffCheckinResult.Fail("rate_limited");

        // Mechanism gate CI-D — tenant-scoped (global AND tenant).
        if (!await mechanismGate.IsActiveAsync(PriorityMechanism.CheckinStaffInitiated, tenantId, ct))
            return StaffCheckinResult.Fail("mechanism_disabled");

        var customerId = await ResolveCustomerByPhoneAsync(customerPhone, ct);
        if (customerId is null)
            return StaffCheckinResult.Fail("customer_not_found");

        // Gate 1: membership VIP hiệu lực (Active + Premium — vé/membership/grant đều set).
        var vipActive = await db.PriorityMemberships.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(m => m.CustomerId == customerId.Value
                && m.Status == PriorityMembershipStatus.Active
                && m.Level == PriorityMembershipLevel.Premium, ct);
        if (!vipActive)
            return StaffCheckinResult.Fail("not_vip");

        // Gate 2: eligibility đầy đủ — opt-in + consent Presence + feature flag.
        var eligibility = await sessions.EvaluateEligibilityAsync(tenantId, customerId.Value, ct);
        if (eligibility != PriorityEligibility.Allowed)
            return StaffCheckinResult.Fail(eligibility switch
            {
                PriorityEligibility.ConsentDenied => "consent_denied",
                PriorityEligibility.NotOptedIn => "not_opted_in",
                PriorityEligibility.FeatureDisabled => "priority_disabled",
                PriorityEligibility.TenantNotFound => "tenant_not_found",
                PriorityEligibility.CustomerNotFound => "customer_not_found",
                _ => "unavailable"
            });

        // Forward tạo session — method Manual, source "staff" (≤20 chars per contract).
        var forward = await sessions.ForwardCheckInAsync(tenantId, new InternalCheckInForward(
            tenantId, customerId.Value, nameof(PriorityCheckInMethod.Manual),
            BookingId: null, IdempotencyKey: null, DeviceId: null, Source: "staff"), ct);
        if (!forward.IsSuccessStatusCode)
        {
            logger?.LogWarning("Staff check-in forward failed HTTP {Status} tenant {TenantId}",
                (int)forward.StatusCode, tenantId);
            return StaffCheckinResult.Fail("forward_failed");
        }

        Guid? sessionId = null;
        var already = false;
        try
        {
            using var doc = await JsonDocument.ParseAsync(
                await forward.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (doc.RootElement.TryGetProperty("sessionId", out var sid) && sid.ValueKind == JsonValueKind.String
                && Guid.TryParse(sid.GetString(), out var parsed))
                sessionId = parsed;
            already = doc.RootElement.TryGetProperty("existing", out var ex) && ex.GetBoolean();
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Staff check-in forward response parse failed — session vẫn có thể đã tạo");
        }

        // Audit append-only — mọi check-in source staff phải truy vết được.
        if (sessionId is not null)
        {
            db.PriorityStaffCheckinAudits.Add(PriorityStaffCheckinAudit.Create(
                tenantId, staffUserId, customerId.Value, sessionId.Value, now));
            await db.SaveChangesAsync(ct);
        }

        logger?.LogInformation(
            "Staff check-in: tenant {TenantId} staff {StaffId} session {SessionId} existing={Existing}",
            tenantId, staffUserId, sessionId, already);
        return new StaffCheckinResult(true, null, sessionId, already);
    }

    /// <summary>
    /// VN phone match tail-9 in-memory. BẮT BUỘC in-memory vì PhoneNumber encrypted at-rest
    /// bằng random-IV DataProtection — ciphertext khác nhau mỗi lần encrypt nên MỌI equality
    /// query SQL trên cột này không bao giờ match (verified empirically 2026-12-23).
    /// Narrowing: staff check-in chỉ áp cho khách VIP → lấy tập customerId VIP-active trước
    /// (nhỏ — pilot hàng chục), decrypt đúng tập đó. TODO(tech-debt): hash-lookup column
    /// (HMAC deterministic) cho resolution tổng quát — cần migration + backfill riêng.
    /// </summary>
    private async Task<Guid?> ResolveCustomerByPhoneAsync(string? phone, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(phone)) return null;
        var digits = new string(phone.Where(char.IsDigit).ToArray());
        if (digits.Length < 9) return null;
        var tail9 = digits[^9..];

        // Full-scan in-memory match — cần phân biệt customer_not_found vs not_vip cho UX
        // (staff cần biết để bán/tặng gói). Pilot scale nhỏ (PG vài nghìn rows) — chấp nhận
        // được; hash-lookup column là fix scale đúng (tech-debt đã ghi).
        var candidates = await db.Customers.IgnoreQueryFilters().AsNoTracking()
            .Where(c => !c.IsDeleted)
            .Select(c => new { c.Id, c.PhoneNumber })
            .ToListAsync(ct);

        foreach (var c in candidates)
        {
            var stored = new string((c.PhoneNumber ?? string.Empty).Where(char.IsDigit).ToArray());
            if (stored.Length >= 9 && stored[^9..] == tail9)
                return c.Id;
        }
        return null;
    }
}
