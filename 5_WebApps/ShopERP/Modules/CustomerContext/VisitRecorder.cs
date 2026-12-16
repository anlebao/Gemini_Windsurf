using Microsoft.EntityFrameworkCore;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.ShopERP.Infrastructure;

namespace VanAn.ShopERP.Modules.CustomerContext;

/// <summary>CC-W2 backfill: một phiên giữ xe cũ (từ Gateway PG) để nhập vào visit log local.</summary>
public sealed record VehicleVisitSeed(
    string? Plate,
    DateTime IssuedAtUtc,
    Guid? CustomerId = null,
    Guid? VehicleSessionId = null);

/// <summary>
/// PR2A: detailed recorder result — dedupe hit cũng trả VisitId để caller
/// link PrioritySessionId (A8). <see cref="Created"/> true = visit mới;
/// <see cref="Deduped"/> true = trúng cửa sổ 4h (visit cũ trả về).
/// VisitId null = không ghi được (thiếu identity / tenant rỗng / race loser không tìm lại được).
/// </summary>
public sealed record VisitRecordResult(Guid? VisitId, bool Created, bool Deduped);

public interface IVisitRecorder
{
    /// <summary>
    /// Ghi một lần đến (append-only, idempotent theo cửa sổ 4 giờ — INV-05).
    /// Trả true khi tạo mới, false khi trùng cửa sổ hoặc thiếu identity.
    /// </summary>
    Task<bool> RecordAsync(
        Guid tenantId,
        VisitSource source,
        VisitConfidence confidence,
        Guid? customerId = null,
        string? deviceId = null,
        Guid? vehicleSessionId = null,
        string? plate = null,
        DateTime? occurredAtUtc = null,
        CancellationToken ct = default);

    /// <summary>
    /// PR2A: bản detailed của <see cref="RecordAsync"/> — trả visitId cả khi dedupe hit
    /// (A8: dedupe hit vẫn cần link session). Contract record/save/notify giữ nguyên.
    /// </summary>
    Task<VisitRecordResult> RecordDetailedAsync(
        Guid tenantId,
        VisitSource source,
        VisitConfidence confidence,
        Guid? customerId = null,
        string? deviceId = null,
        Guid? vehicleSessionId = null,
        string? plate = null,
        DateTime? occurredAtUtc = null,
        CancellationToken ct = default);

    /// <summary>
    /// Backfill lịch sử giữ xe (một lần, ops). Dedupe 4h vẫn áp dụng → idempotent.
    /// Trả số visit mới tạo.
    /// </summary>
    Task<int> BackfillAsync(Guid tenantId, IEnumerable<VehicleVisitSeed> seeds, CancellationToken ct = default);
}

/// <summary>
/// CC-W2 (SRS FR-VS-1..6, D16): ghi visit LOCAL trong ShopERP — không gọi Gateway.
/// Nguồn chính: guard issue (biển số), POS/đơn, QR claim, pickup.
/// </summary>
public class VisitRecorder(ShopERPDbContext db, IVisitNotifier notifier, IMeteringClient? metering = null, VanAn.Shared.Services.IShopFeatureSettingsService? featureSettings = null) : IVisitRecorder
{
    /// <summary>INV-05: một lần đến / identity / 4 giờ.</summary>
    public static readonly TimeSpan DedupeWindow = TimeSpan.FromHours(4);

    public async Task<bool> RecordAsync(
        Guid tenantId,
        VisitSource source,
        VisitConfidence confidence,
        Guid? customerId = null,
        string? deviceId = null,
        Guid? vehicleSessionId = null,
        string? plate = null,
        DateTime? occurredAtUtc = null,
        CancellationToken ct = default)
        => (await RecordDetailedAsync(
            tenantId, source, confidence, customerId, deviceId,
            vehicleSessionId, plate, occurredAtUtc, ct)).Created;

    public async Task<VisitRecordResult> RecordDetailedAsync(
        Guid tenantId,
        VisitSource source,
        VisitConfidence confidence,
        Guid? customerId = null,
        string? deviceId = null,
        Guid? vehicleSessionId = null,
        string? plate = null,
        DateTime? occurredAtUtc = null,
        CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty)
            return new VisitRecordResult(null, false, false);

        var occurredAt = (occurredAtUtc ?? DateTime.UtcNow).ToUniversalTime();
        var plateNormalized = PlateNormalizer.Normalize(plate);

        // CC-W4-V6-2b: issue API trả SessionId rỗng (Guid.Empty) khi walk-in → coi như không có.
        if (vehicleSessionId == Guid.Empty) vehicleSessionId = null;

        var identity = customerId?.ToString("N")
            ?? (string.IsNullOrWhiteSpace(deviceId) ? null : deviceId.Trim().ToLowerInvariant())
            ?? plateNormalized
            // CC-W4-V6-2: walk-in (khách đi bộ/taxi, không xe) — session QR là identity hợp lệ.
            ?? vehicleSessionId?.ToString("N");

        if (string.IsNullOrWhiteSpace(identity))
            return new VisitRecordResult(null, false, false);

        var bucket = occurredAt.Ticks / DedupeWindow.Ticks;

        // CC-W4-V6-F8: quy tắc gộp visit 4h theo flag tenant "Greeting_VisitDedupe_Enabled"
        // (default OFF — mỗi lần phát hiện = 1 visit + 1 báo về quầy).
        // featureSettings null (tests/DI-bypass) → giữ dedupe cũ (INV-05 tests).
        var dedupeOn = featureSettings is null
            || await featureSettings.IsEnabledAsync(tenantId, "Greeting_VisitDedupe_Enabled", ct);

        // Dedupe OFF → key phải unique mỗi call, nếu không unique index DedupeKey
        // vẫn chặn insert (prod log: SQLite Error 19 DedupeKey).
        var dedupeKey = dedupeOn
            ? $"visit:{tenantId:N}:{identity}:{bucket}"
            : $"visit:{tenantId:N}:{identity}:{bucket}:{Guid.NewGuid():N}";

        if (dedupeOn)
        {
            var dup = await db.StoreVisitEvents
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(v => v.DedupeKey == dedupeKey, ct);
            if (dup is not null)
            {
                // Option A: gộp đếm NHƯNG vẫn broadcast arrival — quầy cần biết mỗi lần khách tới.
                if (occurredAtUtc is null)
                {
                    await notifier.NotifyArrivedAsync(new CustomerArrivedDto(
                        dup.Id, dup.CustomerId, dup.PlateNormalized,
                        dup.Source.ToString(), dup.Confidence.ToString(), occurredAt), ct);
                }
                // PR2A (A8): trả visitId để caller link session — dedupe hit vẫn là arrival.
                return new VisitRecordResult(dup.Id, false, true);
            }
        }

        var visit = new StoreVisitEvent(
            new TenantId(tenantId), source, confidence, dedupeKey, occurredAt,
            customerId, deviceId, vehicleSessionId, plateNormalized);
        db.StoreVisitEvents.Add(visit);

        try
        {
            await db.SaveChangesAsync(ct);
            // CC-W4-V6-F7 (SRS §13): KPI metering — fire-and-forget, metadata no-PII.
            _ = metering?.RecordUsageAsync(new MeteringUsageEvent(
                tenantId, "visit.recorded", 1, "count", occurredAt, dedupeKey,
                MetadataJson: $"{{\"source\":\"{source}\",\"confidence\":\"{confidence}\"}}"), null, ct);
            // CC-W4: bao quay realtime — backfill truyen occurredAtUtc nen khong broadcast.
            if (occurredAtUtc is null)
            {
                await notifier.NotifyArrivedAsync(new CustomerArrivedDto(
                    visit.Id, customerId, plateNormalized,
                    source.ToString(), confidence.ToString(), occurredAt), ct);
            }
            return new VisitRecordResult(visit.Id, true, false);
        }
        catch (DbUpdateException)
        {
            // Two callers raced on the same window — unique index rejected the loser.
            db.ChangeTracker.Clear();
            // PR2A (A8): race loser vẫn cần visitId của winner để link session —
            // đọc lại theo dedupeKey (winner đã commit trong connection khác).
            var winner = dedupeOn
                ? await db.StoreVisitEvents
                    .IgnoreQueryFilters()
                    .Where(v => v.DedupeKey == dedupeKey)
                    .Select(v => (Guid?)v.Id)
                    .FirstOrDefaultAsync(ct)
                : null;
            return new VisitRecordResult(winner, false, winner is not null);
        }
    }

    public async Task<int> BackfillAsync(
        Guid tenantId, IEnumerable<VehicleVisitSeed> seeds, CancellationToken ct = default)
    {
        var created = 0;
        foreach (var seed in seeds)
        {
            var confidence = seed.CustomerId is not null
                ? VisitConfidence.Confirmed
                : VisitConfidence.Pseudonymous;

            var ok = await RecordAsync(
                tenantId, VisitSource.Plate, confidence,
                customerId: seed.CustomerId,
                vehicleSessionId: seed.VehicleSessionId,
                plate: seed.Plate,
                occurredAtUtc: seed.IssuedAtUtc,
                ct: ct);

            if (ok)
                created++;
        }

        return created;
    }
}
