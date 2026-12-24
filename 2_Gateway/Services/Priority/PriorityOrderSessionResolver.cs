using System.Net.Http.Json;
using System.Text.Json;

namespace VanAn.Gateway.Services.Priority;

/// <summary>
/// PR-C (VIP ops flow): server-side auto-resolution active priority session khi tạo order.
/// Trước PR-C: client tự gửi PrioritySessionId trong checkout request — 2 vấn đề:
///   ① KhachLink checkout không gửi → order của khách đang ngồi trong quán không link
///     session → không phụ thu VIP, inbox không thấy order.
///   ② Fraud vector: client tự claim sessionId bất kỳ (của người khác / đã expired).
/// Resolver này làm server authoritative: Gateway tự hỏi ShopERP internal (canonical
/// session store, PR2A A1) — session canonical ở SQLite per-tenant, KHÔNG query được
/// từ PG. Fail-open null: lỗi downstream → order tạo bình thường không link/fee
/// (consistent với ApplyPriorityServiceFeeIfEligibleAsync fail-safe hiện có).
/// </summary>
public interface IPriorityOrderSessionResolver
{
    /// <summary>Active session id của customer tại tenant, hoặc null khi không có / downstream lỗi.</summary>
    Task<Guid?> ResolveActiveSessionIdAsync(Guid tenantId, Guid customerId, CancellationToken ct);
}

public sealed class PriorityOrderSessionResolver(
    IPrioritySessionGatewayService sessions,
    Microsoft.Extensions.Logging.ILogger<PriorityOrderSessionResolver> logger) : IPriorityOrderSessionResolver
{
    private static readonly JsonSerializerOptions WireJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public async Task<Guid?> ResolveActiveSessionIdAsync(Guid tenantId, Guid customerId, CancellationToken ct)
    {
        try
        {
            using var resp = await sessions.ForwardGetActiveAsync(tenantId, customerId, ct);
            if (!resp.IsSuccessStatusCode)
                return null;
            var wire = await resp.Content.ReadFromJsonAsync<ActiveSessionEnvelope>(WireJson, ct);
            var a = wire?.Active;
            if (a is null || a.TenantId != tenantId || a.SessionId == Guid.Empty)
                return null;
            // Defence-in-depth: chỉ chấp nhận session thực sự còn hạn server-side báo.
            if (a.ExpiresAt != default && a.ExpiresAt <= DateTime.UtcNow)
                return null;
            return a.SessionId;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex,
                "Priority order session resolve failed tenant={TenantId} (fail-open: order không link session)",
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
        public DateTime CheckedInAt { get; set; }
        public DateTime ExpiresAt { get; set; }
    }
}
