using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services.Priority;

/// <summary>
/// Rank thresholds đã resolve (từ LoyaltyTenantConfig PG hoặc loader ngoài — ShopERP SQLite
/// Ignore LoyaltyTenantConfig nên wiring ShopERP inject loader đọc qua LoyaltyConfigApiClient).
/// </summary>
public sealed record RankThresholdConfig(int? Silver, int? Gold, int? Platinum, int Version)
{
    public bool HasThresholds => Silver.HasValue && Gold.HasValue && Platinum.HasValue;
}

/// <summary>Display DTO cho /vip/me — rank + điểm loyalty hiện tại (không snapshot điểm).</summary>
public sealed record VIPDisplayDto(
    bool Configured,
    VIPRank Rank,
    int Points,
    int? NextThresholdPoints,
    string? BenefitsJson,
    DateTime? RankComputedAt,
    int? RankConfigVersion);

/// <summary>
/// PR2E: kênh notify khi rank TĂNG (rank giảm do refund → không notify, OQ-2).
/// Impl ShopERP → PushNotificationService + NotificationCenterService hiện có (SRS §6 —
/// không xây channel mới). Optional — service hoạt động không cần sink (unit tests).
/// </summary>
public interface IVIPRankNotificationSink
{
    Task NotifyRankUpAsync(TenantId tenantId, Guid customerId, VIPRank newRank, string tenantName, CancellationToken ct = default);
}

public interface ITenantVIPProfileService
{
    /// <summary>Recompute rank từ điểm hiện tại + thresholds hiện tại — pure derive, không increment.
    /// <paramref name="pointsOverride"/> dùng khi caller vừa award qua PG ledger và local mirror chưa kịp sync.</summary>
    Task<VIPRank> RecomputeRankAsync(TenantId tenantId, Guid customerId, int? pointsOverride = null, CancellationToken ct = default);

    /// <summary>Display model cho /vip/me — per-tenant only (AC-07: không aggregate xuyên tenant).</summary>
    Task<VIPDisplayDto> GetVIPDisplayAsync(TenantId tenantId, Guid customerId, CancellationToken ct = default);

    /// <summary>Owner set benefit override (JSON object ≤4KB) — upsert profile nếu chưa có.</summary>
    Task<TenantVIPProfile> SetBenefitOverridesAsync(TenantId tenantId, Guid customerId, string? json, CancellationToken ct = default);

    /// <summary>
    /// Mission event hook: dedupe theo <paramref name="eventKey"/> (sessionId/bookingId) →
    /// ghi MissionCompletion + award PointsReward, rồi RecomputeRank. Trả false = skipped
    /// (replay / no mission config / cap hit).
    /// </summary>
    Task<bool> TryAwardMissionEventAsync(
        TenantId tenantId, Guid customerId, MissionType missionType, string eventKey, CancellationToken ct = default);
}

/// <summary>
/// PR2E (VanAn Priority VIP profile): rank snapshot thin-layer trên Loyalty (D-VIP1).
/// Generic trên IVanAnDbContext — ShopERP SQLite là canonical (loyalty Silo per-tenant).
/// Flag gate: Priority_Enabled OFF → recompute no-op (T17 regression guard); tenant chưa
/// cấu hình thresholds → rank None, loyalty flow không đổi (T18).
/// </summary>
public class TenantVIPProfileService(
    IVanAnDbContext db,
    ILogger<TenantVIPProfileService>? logger = null,
    IOutboxRepository? outbox = null,
    IVIPRankNotificationSink? notificationSink = null,
    Func<TenantId, CancellationToken, Task<bool>>? flagProvider = null,
    VanAn.CoreHub.Services.ILoyaltyPointLedgerService? ledger = null,
    Func<TenantId, CancellationToken, Task<RankThresholdConfig?>>? rankConfigLoader = null) : ITenantVIPProfileService
{
    private static readonly JsonSerializerOptions PayloadJson = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public async Task<VIPRank> RecomputeRankAsync(TenantId tenantId, Guid customerId, int? pointsOverride = null, CancellationToken ct = default)
    {
        // T17: flag OFF → không recompute (loyalty hiện tại byte-identical).
        if (flagProvider is not null && !await flagProvider(tenantId, ct))
            return (await GetProfileAsync(tenantId, customerId, ct))?.CurrentRank ?? VIPRank.None;

        var cfg = await LoadRankConfigAsync(tenantId, ct);

        int points = pointsOverride ?? await GetPointsAsync(tenantId, customerId, ct);
        var newRank = ComputeRank(points, cfg);

        var profile = await GetOrCreateProfileAsync(tenantId, customerId, ct);
        if (profile.CurrentRank == newRank
            && profile.RankConfigVersion == (cfg?.HasThresholds == true ? cfg.Version : (int?)null))
        {
            return profile.CurrentRank; // không đổi → không bump, không event (T5).
        }

        var oldRank = profile.CurrentRank;
        profile.ApplyRank(newRank, DateTime.UtcNow,
            cfg?.HasThresholds == true ? cfg.Version : null);
        await db.SaveChangesAsync(ct);

        if (oldRank != newRank)
        {
            await EmitRankChangedAsync(tenantId, customerId, oldRank, newRank,
                cfg?.Version, points, ct);
            // OQ-2: chỉ notify khi rank TĂNG — rank giảm (refund) vẫn snapshot nhưng không push.
            if (newRank > oldRank && notificationSink is not null)
            {
                var tenantName = await db.Tenants
                    .Where(t => t.Id == tenantId)
                    .Select(t => t.Name)
                    .FirstOrDefaultAsync(ct) ?? tenantId.Value.ToString("N");
                await notificationSink.NotifyRankUpAsync(tenantId, customerId, newRank, tenantName, ct);
            }
        }
        return newRank;
    }

    public async Task<VIPDisplayDto> GetVIPDisplayAsync(TenantId tenantId, Guid customerId, CancellationToken ct = default)
    {
        // T17: flag OFF → ẩn rank hoàn toàn (loyalty display hiện tại không đổi).
        if (flagProvider is not null && !await flagProvider(tenantId, ct))
            return new VIPDisplayDto(false, VIPRank.None,
                await GetPointsAsync(tenantId, customerId, ct), null, null, null, null);

        var cfg = await LoadRankConfigAsync(tenantId, ct);
        bool configured = cfg?.HasThresholds == true;

        int points = await GetPointsAsync(tenantId, customerId, ct);
        var profile = await GetProfileAsync(tenantId, customerId, ct);

        // Display rank = snapshot nếu có; tenant configured mà chưa profile → derive live (không ghi).
        var rank = configured
            ? (profile?.CurrentRank ?? ComputeRank(points, cfg))
            : VIPRank.None;

        int? nextThreshold = null;
        if (configured)
        {
            var ladder = new[] { cfg!.Silver!.Value, cfg.Gold!.Value, cfg.Platinum!.Value };
            nextThreshold = ladder.FirstOrDefault(t => points < t);
            if (nextThreshold == 0) nextThreshold = null; // đã max
        }

        return new VIPDisplayDto(
            configured, rank, points, nextThreshold,
            profile?.BenefitOverridesJson,
            profile?.RankComputedAt,
            configured ? cfg!.Version : null);
    }

    public async Task<TenantVIPProfile> SetBenefitOverridesAsync(
        TenantId tenantId, Guid customerId, string? json, CancellationToken ct = default)
    {
        var profile = await GetOrCreateProfileAsync(tenantId, customerId, ct);
        profile.SetBenefitOverrides(json);
        await db.SaveChangesAsync(ct);
        return profile;
    }

    public async Task<bool> TryAwardMissionEventAsync(
        TenantId tenantId, Guid customerId, MissionType missionType, string eventKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(eventKey))
            throw new ArgumentException("eventKey required for dedupe.", nameof(eventKey));

        // T17: flag OFF → không award mission mới.
        if (flagProvider is not null && !await flagProvider(tenantId, ct))
            return false;

        var mission = await db.Missions
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(m => m.TenantId == tenantId
                && m.MissionType == missionType && m.IsActive && !m.IsDeleted, ct);
        if (mission is null)
            return false; // tenant không config mission → no-op (T6).

        // Dedupe theo eventKey trong Metadata (sessionId/bookingId) — replay-safe (T9).
        bool already = await db.MissionCompletions
            .IgnoreQueryFilters()
            .AnyAsync(c => c.TenantId == tenantId && c.CustomerId == customerId
                && c.MissionId == mission.Id && c.Metadata != null && c.Metadata.Contains(eventKey), ct);
        if (already)
            return false;

        // One-time / daily-cap guards (mirror MissionService rules — T8/T11).
        if (mission.IsOneTime)
        {
            bool done = await db.MissionCompletions
                .IgnoreQueryFilters()
                .AnyAsync(c => c.TenantId == tenantId && c.CustomerId == customerId && c.MissionId == mission.Id, ct);
            if (done) return false;
        }
        else if (mission.DailyCap.HasValue)
        {
            var today = DateTime.UtcNow.Date;
            int todayCount = await db.MissionCompletions
                .IgnoreQueryFilters()
                .CountAsync(c => c.TenantId == tenantId && c.CustomerId == customerId
                    && c.MissionId == mission.Id && c.CompletedAt >= today, ct);
            if (todayCount >= mission.DailyCap.Value) return false;
        }

        // Award TRƯỚC completion-write: ledger idempotency key chịu trách nhiệm chống
        // double-award khi crash giữa 2 bước (card §3.3: key mission-{id}-{customer}-{event}).
        int awarded = 0;
        int? knownBalance = null;
        if (ledger is not null)
        {
            var res = await ledger.AwardAsync(new AwardRequest
            {
                CustomerId = customerId,
                TenantId = tenantId.Value,
                Points = mission.PointsReward,
                Reason = $"Mission: {mission.Title}",
                IdempotencyKey = $"mission-{mission.Id}-{customerId}-{eventKey}"
            }, ct);
            if (res.Status is LedgerOperationStatus.Rejected or LedgerOperationStatus.Error)
                return false;
            if (res.Status == LedgerOperationStatus.Success)
            {
                awarded = mission.PointsReward;
                knownBalance = res.NewBalance;
            }
            // Skipped (budget exhausted / ledger-level duplicate) → vẫn đánh dấu event đã xử lý.
        }
        else
        {
            // Embedded/test path — ghi trực tiếp Silo row (ledger kế thừa idempotency ở
            // MissionCompletion dedupe phía trên).
            var rewards = await db.LoyaltyRewards
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(r => r.TenantId == tenantId && r.CustomerId == customerId, ct);
            if (rewards is null)
            {
                rewards = new LoyaltyRewards(tenantId, customerId);
                db.LoyaltyRewards.Add(rewards);
            }
            rewards.AddPoints(mission.PointsReward, $"Mission: {mission.Title}");
            awarded = mission.PointsReward;
        }

        var completion = new MissionCompletion(
            tenantId, customerId, mission.Id, awarded,
            JsonSerializer.Serialize(new { eventKey }, PayloadJson));
        db.MissionCompletions.Add(completion);

        var profile = await GetOrCreateProfileAsync(tenantId, customerId, ct);
        profile.MarkMissionEvent(DateTime.UtcNow);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            // T10 race: unique violation / concurrent insert → treat as dedupe-loss, no crash.
            logger?.LogWarning(ex, "Mission event {EventKey} race for customer {CustomerId} — treating as dedupe",
                eventKey, customerId);
            if (db is DbContext ctx) ctx.ChangeTracker.Clear();
            return false;
        }

        if (ledger is null && awarded > 0)
        {
            knownBalance = await db.LoyaltyRewards
                .IgnoreQueryFilters()
                .Where(r => r.TenantId == tenantId && r.CustomerId == customerId)
                .Select(r => (int?)r.PointBalance)
                .FirstOrDefaultAsync(ct);
        }

        // Rank recompute sau award — mission points có thể đẩy qua ngưỡng.
        await RecomputeRankAsync(tenantId, customerId, knownBalance, ct);
        return true;
    }

    // ── internals ───────────────────────────────────────────────────────────

    private async Task<RankThresholdConfig?> LoadRankConfigAsync(TenantId tenantId, CancellationToken ct)
    {
        if (rankConfigLoader is not null)
            return await rankConfigLoader(tenantId, ct);
        var cfg = await db.LoyaltyTenantConfigs
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.TenantId == tenantId, ct);
        return cfg is null ? null
            : new RankThresholdConfig(cfg.RankSilverThreshold, cfg.RankGoldThreshold, cfg.RankPlatinumThreshold, cfg.RankConfigVersion);
    }

    private static VIPRank ComputeRank(int points, RankThresholdConfig? cfg)
    {
        if (cfg?.HasThresholds != true) return VIPRank.None;
        if (points >= cfg.Platinum!.Value) return VIPRank.Platinum;
        if (points >= cfg.Gold!.Value) return VIPRank.Gold;
        if (points >= cfg.Silver!.Value) return VIPRank.Silver;
        return VIPRank.None;
    }

    private async Task<int> GetPointsAsync(TenantId tenantId, Guid customerId, CancellationToken ct)
    {
        // C1/D-VIP1: Silo authoritative = LoyaltyRewards per-tenant row; fallback
        // Customer.LoyaltyPoints khi chưa có row (customer tồn tại nhưng chưa earn).
        var balance = await db.LoyaltyRewards
            .IgnoreQueryFilters()
            .Where(r => r.TenantId == tenantId && r.CustomerId == customerId)
            .Select(r => (int?)r.PointBalance)
            .FirstOrDefaultAsync(ct);
        if (balance.HasValue) return balance.Value;

        return await db.Customers
            .IgnoreQueryFilters()
            .Where(c => c.TenantId == tenantId && c.Id == customerId)
            .Select(c => c.LoyaltyPoints)
            .FirstOrDefaultAsync(ct);
    }

    private Task<TenantVIPProfile?> GetProfileAsync(TenantId tenantId, Guid customerId, CancellationToken ct)
        => db.TenantVIPProfiles
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.TenantId == tenantId && p.CustomerId == customerId, ct);

    private async Task<TenantVIPProfile> GetOrCreateProfileAsync(TenantId tenantId, Guid customerId, CancellationToken ct)
    {
        var profile = await GetProfileAsync(tenantId, customerId, ct);
        if (profile is null)
        {
            profile = TenantVIPProfile.Create(tenantId, customerId);
            db.TenantVIPProfiles.Add(profile);
        }
        return profile;
    }

    private async Task EmitRankChangedAsync(
        TenantId tenantId, Guid customerId, VIPRank oldRank, VIPRank newRank,
        int? configVersion, int points, CancellationToken ct)
    {
        if (outbox is null) return;
        var payload = JsonSerializer.Serialize(new
        {
            eventId = Guid.NewGuid(),
            tenantId = tenantId.Value,
            customerId,
            oldRank = oldRank.ToString(),
            newRank = newRank.ToString(),
            rankConfigVersion = configVersion,
            points,
            occurredAtUtc = DateTime.UtcNow
        }, PayloadJson);
        await outbox.EnqueueAsync(new OutboxEvent(
            tenantId, new ElectronicInvoiceId(Guid.Empty),
            EventTypes.VIPRankChanged, payload, correlationId: customerId), ct);
        await db.SaveChangesAsync(ct); // persist outbox message — profile đã save trước đó.
    }
}
