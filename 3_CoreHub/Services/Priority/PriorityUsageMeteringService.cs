using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;

namespace VanAn.CoreHub.Services.Priority;

/// <summary>PR3A ingest surface — mọi method fail-open tuyệt đối (G9), KHÔNG BAO GIỜ throw.</summary>
public interface IPriorityUsageMeteringService
{
    /// <summary>mỗi priority check-in validated — key `priority:checkin:{sessionId}` (1 lần/session).</summary>
    Task RecordCheckInAsync(TenantId tenantId, Guid sessionId, DateTime occurredAtUtc, CancellationToken ct = default);

    /// <summary>tenant SaaS gói Priority — key `priority:membership:{tenantId}:{yyyy-MM}` (monthly dedupe).</summary>
    Task RecordMembershipMonthAsync(TenantId tenantId, string monthKey, CancellationToken ct = default);

    /// <summary>phí nền tảng B2B tính từ check-in volume tháng — key `priority:platform:{tenantId}:{yyyy-MM}`.</summary>
    Task RecordPlatformVolumeAsync(TenantId tenantId, decimal checkInCount, string monthKey, CancellationToken ct = default);
}

/// <summary>
/// PR3A (task_pr3a §4.2): wrap <see cref="IMeteringClient"/> cho priority usage.
/// - Fail-open TUYỆT ĐỐI (master plan §2.11): nuốt mọi exception — priority check-in
///   KHÔNG BAO GIỜ bị chặn vì metering down. Lỗi chỉ log warning.
/// - Feature flag `Metering:PriorityEnabled` (default ON sau rollout; OFF → no-op —
///   rollback path card §8).
/// - Scoped rate resolution (Issue #197): attributes resolve per-call qua
///   <see cref="IMeteringTenantAttributeResolver"/> khi host cung cấp.
/// - Caller identity: reuse `Metering:CallerId` env của host (GĐ-1 — caller `priority`
///   riêng là OQ-1 ops decision, không đụng code).
/// </summary>
public class PriorityUsageMeteringService(
    IMeteringClient? metering,
    IMeteringTenantAttributeResolver? attributeResolver,
    IConfiguration configuration,
    ILogger<PriorityUsageMeteringService>? logger = null) : IPriorityUsageMeteringService
{
    private bool IsEnabled
        => !string.Equals(configuration["Metering:PriorityEnabled"], "false", StringComparison.OrdinalIgnoreCase);

    public async Task RecordCheckInAsync(TenantId tenantId, Guid sessionId, DateTime occurredAtUtc, CancellationToken ct = default)
        => await SafeRecordAsync(new MeteringUsageEvent(
            tenantId.Value, "priority.checkin", 1m, "checkin", occurredAtUtc.ToUniversalTime(),
            $"priority:checkin:{sessionId}",
            TaskRef: sessionId.ToString()), tenantId.Value, ct);

    public async Task RecordMembershipMonthAsync(TenantId tenantId, string monthKey, CancellationToken ct = default)
        => await SafeRecordAsync(new MeteringUsageEvent(
            tenantId.Value, "priority.membership", 1m, "module-month", DateTime.UtcNow,
            $"priority:membership:{tenantId.Value}:{monthKey}",
            TaskRef: $"membership:{monthKey}"), tenantId.Value, ct);

    public async Task RecordPlatformVolumeAsync(TenantId tenantId, decimal checkInCount, string monthKey, CancellationToken ct = default)
    {
        if (checkInCount <= 0m)
            return; // tenant không usage → không ingest (card §6 T11)
        await SafeRecordAsync(new MeteringUsageEvent(
            tenantId.Value, "priority.platform", checkInCount, "checkin", DateTime.UtcNow,
            $"priority:platform:{tenantId.Value}:{monthKey}",
            TaskRef: $"platform:{monthKey}"), tenantId.Value, ct);
    }

    /// <summary>G9 absolute: mọi failure → log + return (không throw lên nghiệp vụ).</summary>
    private async Task SafeRecordAsync(MeteringUsageEvent evt, Guid tenantId, CancellationToken ct)
    {
        try
        {
            if (!IsEnabled || metering is null)
                return;

            MeteringTenantAttributes? attrs = null;
            if (attributeResolver is not null)
            {
                try { attrs = await attributeResolver.ResolveAsync(tenantId, ct); }
                catch (Exception ex) { logger?.LogWarning(ex, "Priority metering: attribute resolve failed for tenant {TenantId}", tenantId); }
            }

            var ok = await metering.RecordUsageAsync(evt, attrs, CancellationToken.None);
            if (!ok)
                logger?.LogWarning("Priority metering dropped event {ServiceCode} tenant={TenantId} key={Key}",
                    evt.ServiceCode, tenantId, evt.IdempotencyKey);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Priority metering failed-open: {ServiceCode} tenant={TenantId} key={Key}",
                evt.ServiceCode, tenantId, evt.IdempotencyKey);
        }
    }
}
