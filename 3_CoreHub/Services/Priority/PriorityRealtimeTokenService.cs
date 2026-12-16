using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;

namespace VanAn.CoreHub.Services.Priority;

/// <summary>
/// PR2B (task card §4.1): short-lived token cho staff join priority SignalR group.
/// IDataProtection purpose "PriorityRealtimeToken.v1" — KHÔNG phải JWT, không lộ claims,
/// max 10 phút. Hub validate token → join group `priority_tenant_{tenantId}`.
/// </summary>
public interface IPriorityRealtimeTokenService
{
    /// <summary>Token cho staff user trong tenant; lifetime mặc định 10 phút.</summary>
    string CreateToken(Guid tenantId, Guid staffUserId, TimeSpan? lifetime = null);

    /// <summary>Validate + khớp tenant → staffUserId; expired/invalid/wrong-tenant → null.</summary>
    Guid? ValidateToken(string token, Guid tenantId);
}

public sealed class PriorityRealtimeTokenService : IPriorityRealtimeTokenService
{
    private const string Purpose = "PriorityRealtimeToken.v1";
    private static readonly TimeSpan MaxLifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan DefaultLifetime = TimeSpan.FromMinutes(10);

    private readonly ITimeLimitedDataProtector _protector;
    private readonly ILogger<PriorityRealtimeTokenService>? _logger;

    public PriorityRealtimeTokenService(
        IDataProtectionProvider provider,
        ILogger<PriorityRealtimeTokenService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _protector = provider.CreateProtector(Purpose).ToTimeLimitedDataProtector();
        _logger = logger;
    }

    public string CreateToken(Guid tenantId, Guid staffUserId, TimeSpan? lifetime = null)
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("TenantId cannot be empty.", nameof(tenantId));
        if (staffUserId == Guid.Empty)
            throw new ArgumentException("StaffUserId cannot be empty.", nameof(staffUserId));

        var ttl = lifetime ?? DefaultLifetime;
        if (ttl <= TimeSpan.Zero || ttl > MaxLifetime)
            throw new ArgumentOutOfRangeException(nameof(lifetime), "Lifetime must be > 0 and <= 10 minutes.");

        // Payload: tenant|staff — plain-text structure bên trong protected blob.
        var payload = $"{tenantId:N}|{staffUserId:N}";
        return _protector.Protect(payload, ttl);
    }

    public Guid? ValidateToken(string token, Guid tenantId)
    {
        if (string.IsNullOrWhiteSpace(token) || tenantId == Guid.Empty)
            return null;

        try
        {
            var payload = _protector.Unprotect(token, out var _);
            var parts = payload.Split('|');
            if (parts.Length != 2
                || !Guid.TryParse(parts[0], out var tokenTenant)
                || !Guid.TryParse(parts[1], out var staffUserId))
            {
                return null;
            }
            return tokenTenant == tenantId ? staffUserId : null;
        }
        catch (Exception ex)
        {
            // Expired (payload lifetime) + malformed both land here — deny silently.
            _logger?.LogDebug("PriorityRealtimeToken validate failed ({Reason})", ex.GetType().Name);
            return null;
        }
    }
}
