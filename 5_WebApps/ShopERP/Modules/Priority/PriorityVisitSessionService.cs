using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Services.Priority;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Modules.CustomerContext;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;

namespace VanAn.ShopERP.Modules.Priority;

/// <summary>PR2A §4.2: command cho priority check-in — tất cả thời gian UTC server-side.</summary>
public sealed record PriorityCheckInCommand(
    Guid TenantId,
    Guid CustomerId,
    PriorityCheckInMethod Method,
    Guid? BookingId = null,
    string? IdempotencyKey = null,
    string? DeviceId = null,
    DateTime? UtcNow = null,
    string? CheckInSource = null);

/// <summary>Kết quả check-in — Existing=true khi replay idempotency/open-session.</summary>
public sealed record PriorityCheckInResult(
    Guid SessionId,
    bool Existing,
    PriorityVisitSessionStatus Status,
    DateTime CheckedInAt,
    DateTime ExpiresAt);

/// <summary>Kết quả check-out — Found=false → controller trả 404 generic (no oracle).</summary>
public sealed record PriorityCheckOutResult(
    bool Found,
    bool Changed,
    PriorityVisitSessionStatus Status,
    DateTime? EndedAt);

/// <summary>
/// PR2A (card §4.2): write path cho priority visit session trong ShopERP SQLite.
/// - Một open session / (tenant, customer) — unique OpenSessionKey (A5).
/// - Session + visit-link + outbox event trong CÙNG một SaveChanges (T20 atomicity).
///   VisitRecorder chạy TRƯỚC và tự commit (dedupe race của nó clear tracker) — theo
///   card §4.2 step 5: recorder hoàn tất trước, session write sau; crash giữa hai bước
///   để lại visit append-only chưa link (retry/dedupe path link lại được).
/// - Race unique OpenSessionKey/IdempotencyKey → DbUpdateException → reload + Existing=true.
/// - Không query Customer local (A13 — canonical logical reference, Gateway đã validate).
/// </summary>
public interface IPriorityVisitSessionService
{
    Task<PriorityCheckInResult> CheckInAsync(PriorityCheckInCommand cmd, CancellationToken ct);
    Task<PriorityCheckOutResult> CheckOutAsync(Guid tenantId, Guid sessionId, Guid customerId, CancellationToken ct);
    Task<PriorityVisitSession?> GetActiveSessionAsync(Guid tenantId, Guid customerId, DateTime utcNow, CancellationToken ct);
    Task<int> ExpireDueSessionsAsync(DateTime utcNow, int batchSize, CancellationToken ct);
}

public sealed class PriorityVisitSessionService(
    ShopERPDbContext db,
    IVisitRecorder recorder,
    IOutboxRepository outbox,
    IPrioritySessionTimeoutProvider timeouts,
    IPriorityUsageMeteringService? usageMetering = null,
    IPriorityStaffNotificationService? staffNotifier = null,
    VanAn.CoreHub.Services.Priority.ITenantVIPProfileService? vipService = null,
    ILogger<PriorityVisitSessionService>? logger = null) : IPriorityVisitSessionService
{
    private static readonly JsonSerializerOptions PayloadJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public async Task<PriorityCheckInResult> CheckInAsync(PriorityCheckInCommand cmd, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        if (cmd.TenantId == Guid.Empty)
            throw new ArgumentException("TenantId cannot be empty.", nameof(cmd));
        if (cmd.CustomerId == Guid.Empty)
            throw new ArgumentException("CustomerId cannot be empty.", nameof(cmd));
        if (!Enum.IsDefined(cmd.Method))
            throw new ArgumentException("Invalid check-in method.", nameof(cmd));

        var now = (cmd.UtcNow ?? DateTime.UtcNow).ToUniversalTime();
        var tenantId = new TenantId(cmd.TenantId);
        var openKey = PriorityVisitSession.BuildOpenSessionKey(cmd.TenantId, cmd.CustomerId);

        // Step 2 — lazy-expire session mở đã quá hạn (A9): đóng + event trước khi quyết định.
        var open = await db.PriorityVisitSessions
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.OpenSessionKey == openKey, ct);
        if (open is not null && open.IsExpiredAt(now))
        {
            open.Expire(now);
            await EnqueueSessionEndedAsync(open, now, ct);
            await db.SaveChangesAsync(ct);
            open = null;
        }

        // Step 3 — open session còn hiệu lực → idempotent existing (không visit/event mới).
        if (open is not null)
            return ToResult(open, existing: true);

        // Step 4 — replay theo IdempotencyKey → trả session cũ.
        if (!string.IsNullOrWhiteSpace(cmd.IdempotencyKey))
        {
            var key = cmd.IdempotencyKey.Trim();
            var replayed = await db.PriorityVisitSessions
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(s => s.TenantId == tenantId
                    && s.CustomerId == cmd.CustomerId
                    && s.IdempotencyKey == key, ct);
            if (replayed is not null)
                return ToResult(replayed, existing: true);
        }

        // Step 5 — ghi/nhận visit TRƯỚC (recorder tự SaveChanges + có thể clear tracker).
        var (source, confidence) = MapMethod(cmd.Method);
        var record = await recorder.RecordDetailedAsync(
            cmd.TenantId, source, confidence,
            customerId: cmd.CustomerId,
            deviceId: cmd.DeviceId,
            occurredAtUtc: now,
            ct: ct);

        // Step 6 — timeout per-tenant (A4) + tạo session mới.
        var timeout = await timeouts.GetTimeoutAsync(cmd.TenantId, ct);
        var session = PriorityVisitSession.Create(
            tenantId, cmd.CustomerId, cmd.Method, now, timeout, openKey,
            bookingId: cmd.BookingId,
            idempotencyKey: cmd.IdempotencyKey,
            checkInSource: cmd.CheckInSource);
        db.PriorityVisitSessions.Add(session);

        // Step 7 — cùng transaction: link visit (A8 — chỉ khi chưa link/cùng session)
        // + enqueue PriorityCheckInCompleted. KHÔNG overwrite visit link tới session khác.
        if (record.VisitId is Guid visitId)
        {
            var visit = await db.StoreVisitEvents
                .IgnoreQueryFilters()
                .SingleOrDefaultAsync(v => v.Id == visitId, ct);
            if (visit is not null && visit.PrioritySessionId is null)
                visit.LinkPrioritySession(session.Id);
        }

        await outbox.EnqueueAsync(new OutboxEvent(
            tenantId, new ElectronicInvoiceId(Guid.Empty),
            EventTypes.PriorityCheckInCompleted,
            JsonSerializer.Serialize(new
            {
                eventId = Guid.NewGuid(),
                sessionId = session.Id,
                tenantId = cmd.TenantId,
                customerId = cmd.CustomerId,
                method = cmd.Method.ToString(),
                bookingId = cmd.BookingId,
                occurredAtUtc = now,
                correlationId = session.Id
            }, PayloadJson),
            correlationId: session.Id), ct);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Step 9 — race unique OpenSessionKey/IdempotencyKey: đọc lại session thắng race.
            // Visit đã append giữ nguyên (không xoá history); không overwrite link của session khác.
            db.ChangeTracker.Clear();
            var winner = await db.PriorityVisitSessions
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(s => s.OpenSessionKey == openKey, ct)
                ?? await db.PriorityVisitSessions
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(s => s.TenantId == tenantId
                        && s.CustomerId == cmd.CustomerId
                        && s.IdempotencyKey != null
                        && s.IdempotencyKey == cmd.IdempotencyKey, ct)
                ?? throw new InvalidOperationException(
                    "Check-in unique constraint violated but no winning session found."); // lỗi thật — bubble up
            return ToResult(winner, existing: true);
        }

        // Step 7.4 — PR2E mission hook AFTER commit (fail-open): PriorityCheckIn mission
        // award + rank recompute. Lỗi không làm hỏng check-in (precedent staffNotifier B10).
        // eventKey = sessionId → consumer replay/retry dedupe (card §3.3 idempotency key).
        if (vipService is not null)
        {
            try
            {
                await vipService.TryAwardMissionEventAsync(
                    tenantId, cmd.CustomerId, MissionType.PriorityCheckIn,
                    $"session-{session.Id}", CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "VIP mission hook failed: session={SessionId}", session.Id);
            }
        }

        // Step 7.5 — PR2B fan-out AFTER commit (card §4.3 step 7): không trong
        // transaction, fail-open (B10) — lỗi notify không làm hỏng check-in.
        if (staffNotifier is not null)
        {
            try
            {
                await staffNotifier.NotifySessionCreatedAsync(session, CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Priority staff fan-out failed: session={SessionId}", session.Id);
            }
        }

        // Step 8 — PR3A metering fire-and-forget (fail-open G9 — không block check-in).
        // Wrapper lo attributes + key format + enabled flag; lỗi nuốt bên trong.
        if (usageMetering is not null)
        {
            try
            {
                _ = usageMetering.RecordCheckInAsync(tenantId, session.Id, now, CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Priority check-in metering dropped: session={SessionId}", session.Id);
            }
        }

        return ToResult(session, existing: false);
    }

    public async Task<PriorityCheckOutResult> CheckOutAsync(
        Guid tenantId, Guid sessionId, Guid customerId, CancellationToken ct)
    {
        var session = await db.PriorityVisitSessions
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.Id == sessionId, ct);

        // Generic not-found: session khác tenant/customer → 404 (no oracle — card §6 T29/tenant isolation).
        if (session is null
            || session.TenantId != new TenantId(tenantId)
            || session.CustomerId != customerId)
        {
            return new PriorityCheckOutResult(false, false, PriorityVisitSessionStatus.Active, null);
        }

        if (!session.IsOpen())
            return new PriorityCheckOutResult(true, false, session.Status, session.EndedAt);

        var now = DateTime.UtcNow;
        session.Checkout(now);
        await EnqueueSessionEndedAsync(session, now, ct);
        await db.SaveChangesAsync(ct);
        return new PriorityCheckOutResult(true, true, session.Status, session.EndedAt);
    }

    public async Task<PriorityVisitSession?> GetActiveSessionAsync(
        Guid tenantId, Guid customerId, DateTime utcNow, CancellationToken ct)
    {
        var now = utcNow.ToUniversalTime();
        var open = await db.PriorityVisitSessions
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(
                s => s.OpenSessionKey == PriorityVisitSession.BuildOpenSessionKey(tenantId, customerId), ct);

        if (open is null)
            return null;

        // A9 lazy-expire: session quá hạn đóng ngay trên read path + đúng 1 outbox event.
        if (open.IsExpiredAt(now))
        {
            open.Expire(now);
            await EnqueueSessionEndedAsync(open, now, ct);
            await db.SaveChangesAsync(ct);
            return null;
        }

        return open;
    }

    public async Task<int> ExpireDueSessionsAsync(DateTime utcNow, int batchSize, CancellationToken ct)
    {
        var now = utcNow.ToUniversalTime();
        var due = await db.PriorityVisitSessions
            .IgnoreQueryFilters()
            .Where(s => s.OpenSessionKey != null && s.ExpiresAt <= now)
            .OrderBy(s => s.ExpiresAt)
            .Take(Math.Max(1, batchSize))
            .ToListAsync(ct);

        var expired = 0;
        foreach (var session in due)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                // Per-session transaction (card §4.6): một session lỗi không kill batch.
                session.Expire(now);
                await EnqueueSessionEndedAsync(session, now, ct);
                await db.SaveChangesAsync(ct);
                expired++;
            }
            catch (DbUpdateException ex)
            {
                db.ChangeTracker.Clear();
                logger?.LogWarning(ex, "ExpireDueSessions: save failed for session={SessionId}", session.Id);
            }
        }
        return expired;
    }

    private static (VisitSource Source, VisitConfidence Confidence) MapMethod(PriorityCheckInMethod method)
        => method switch
        {
            PriorityCheckInMethod.Qr => (VisitSource.Qr, VisitConfidence.Confirmed),
            PriorityCheckInMethod.Geofence => (VisitSource.Geofence, VisitConfidence.Inferred),
            PriorityCheckInMethod.Booking => (VisitSource.Booking, VisitConfidence.Confirmed),
            PriorityCheckInMethod.Manual => (VisitSource.Manual, VisitConfidence.Confirmed),
            _ => (VisitSource.Manual, VisitConfidence.Confirmed)
        };

    private async Task EnqueueSessionEndedAsync(PriorityVisitSession session, DateTime occurredAtUtc, CancellationToken ct)
        => await outbox.EnqueueAsync(new OutboxEvent(
            session.TenantId, new ElectronicInvoiceId(Guid.Empty),
            EventTypes.PrioritySessionEnded,
            JsonSerializer.Serialize(new
            {
                eventId = Guid.NewGuid(),
                sessionId = session.Id,
                tenantId = session.TenantId.Value,
                customerId = session.CustomerId,
                method = session.CheckInMethod.ToString(),
                endReason = session.EndReason?.ToString(),
                endedAtUtc = session.EndedAt,
                occurredAtUtc
            }, PayloadJson),
            correlationId: session.Id), ct);

    private static PriorityCheckInResult ToResult(PriorityVisitSession s, bool existing)
        => new(s.Id, existing, s.Status, s.CheckedInAt, s.ExpiresAt);
}
