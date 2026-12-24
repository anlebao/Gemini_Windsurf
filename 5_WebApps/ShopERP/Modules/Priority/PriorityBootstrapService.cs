using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.ShopERP.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;

namespace VanAn.ShopERP.Modules.Priority;

/// <summary>Kết quả consume — fail chung cho attacker, chi tiết chỉ log server-side.</summary>
public enum BootstrapConsumeResult
{
    Valid = 0,
    Invalid = 1,
    Expired = 2,
    AlreadyConsumed = 3
}

public sealed record BootstrapConsumeOutcome(
    BootstrapConsumeResult Result,
    Guid CustomerId,
    Guid TenantId,
    string PlanCode);

/// <summary>
/// PR-B (magic QR onboarding): mint + consume bootstrap token cho khách lần đầu tại quầy.
/// - Raw token: 32 byte random, base64url — trả về đúng 1 lần lúc mint, KHÔNG persist.
/// - Persist SHA256 hash hex (64 chars) — DB leak không lộ raw token.
/// - TTL mặc định 30 phút (QR tại quầy dùng ngay); single-use enforce bằng ConsumedAtUtc.
/// - Consume fail-close: invalid/expired/consumed đều không leak thông tin gì ra client
///   ngoài enum result (phân biệt để UX hiển thị đúng — không phải attack surface vì
///   attacker không gain gì từ việc biết token expired vs invalid).
/// </summary>
public interface IPriorityBootstrapService
{
    Task<(string RawToken, Guid TokenId)> MintAsync(
        Guid tenantId, Guid customerId, string planCode, Guid? staffUserId, CancellationToken ct);
    Task<BootstrapConsumeOutcome> ConsumeAsync(string? rawToken, CancellationToken ct);
}

public sealed class PriorityBootstrapService(
    ShopERPDbContext db,
    ILogger<PriorityBootstrapService> logger) : IPriorityBootstrapService
{
    /// <summary>TTL cố định MVP — QR tại quầy dùng trong vài phút; 30' đủ an toàn cho cả in ticket.</summary>
    public static readonly TimeSpan TokenTtl = TimeSpan.FromMinutes(30);

    public async Task<(string RawToken, Guid TokenId)> MintAsync(
        Guid tenantId, Guid customerId, string planCode, Guid? staffUserId, CancellationToken ct)
    {
        var rawBytes = RandomNumberGenerator.GetBytes(32);
        var rawToken = Convert.ToBase64String(rawBytes)
            .Replace('+', '-').Replace('/', '_').TrimEnd('=');
        var hash = ComputeHash(rawToken);

        var entity = PriorityBootstrapToken.Create(
            new TenantId(tenantId),
            customerId,
            planCode,
            hash,
            DateTime.UtcNow.Add(TokenTtl),
            staffUserId);
        _ = db.PriorityBootstrapTokens.Add(entity);
        _ = await db.SaveChangesAsync(ct);

        logger.LogInformation("Bootstrap token minted: id={TokenId} tenant={TenantId} customer={CustomerId} staff={StaffUserId}",
            entity.Id, tenantId, customerId, staffUserId);
        return (rawToken, entity.Id);
    }

    public async Task<BootstrapConsumeOutcome> ConsumeAsync(string? rawToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rawToken) || rawToken.Length > 128)
            return new BootstrapConsumeOutcome(BootstrapConsumeResult.Invalid, Guid.Empty, Guid.Empty, string.Empty);

        var hash = ComputeHash(rawToken);
        var entity = await db.PriorityBootstrapTokens
            .IgnoreQueryFilters()
            .Where(t => !t.IsDeleted && t.TokenHash == hash)
            .FirstOrDefaultAsync(ct);

        if (entity is null)
        {
            logger.LogWarning("Bootstrap consume: token hash not found");
            return new BootstrapConsumeOutcome(BootstrapConsumeResult.Invalid, Guid.Empty, Guid.Empty, string.Empty);
        }

        var now = DateTime.UtcNow;
        if (entity.IsConsumed)
        {
            logger.LogWarning("Bootstrap consume: token {TokenId} already consumed", entity.Id);
            return new BootstrapConsumeOutcome(BootstrapConsumeResult.AlreadyConsumed, Guid.Empty, Guid.Empty, string.Empty);
        }
        if (entity.IsExpired(now))
        {
            logger.LogWarning("Bootstrap consume: token {TokenId} expired", entity.Id);
            return new BootstrapConsumeOutcome(BootstrapConsumeResult.Expired, Guid.Empty, Guid.Empty, string.Empty);
        }

        entity.Consume(now);
        _ = await db.SaveChangesAsync(ct);
        logger.LogInformation("Bootstrap token consumed: id={TokenId} customer={CustomerId}", entity.Id, entity.CustomerId);

        return new BootstrapConsumeOutcome(
            BootstrapConsumeResult.Valid,
            entity.CustomerId,
            entity.TenantId.Value,
            entity.PlanCode);
    }

    public static string ComputeHash(string rawToken)
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(rawToken));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
