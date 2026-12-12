using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;

namespace VanAn.Gateway.Services;

/// <summary>
/// I5-P2 — platform corpus sync: mirror đúng 2 nguồn mà public search nhìn thấy
/// (FeaturedProducts + Tenants active/pending) → ProductKnowledge của PlatformTenant
/// trên vanan-ai, qua dedicated "gateway-ingest" caller (scope ingest, allowlist
/// platform tenant). FullSync replace-by-source → rows xoá khỏi nguồn cũng xoá
/// khỏi corpus. Poll mỗi `Concierge:CorpusSyncMinutes` (default 15).
///
/// Self-disable khi forwarder/ingest caller chưa config (staging/main-sln an toàn).
/// Idempotency-Key = content hash → dữ liệu không đổi = server-side replay skip.
/// </summary>
public sealed class PlatformCorpusSyncWorker(
    IServiceScopeFactory scopeFactory,
    TenantAiForwarder forwarder,
    IConfiguration config,
    ILogger<PlatformCorpusSyncWorker> logger) : BackgroundService
{
    private string? _lastHash;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue("Concierge:CorpusSyncEnabled", true))
        {
            logger.LogInformation("Platform corpus sync disabled (Concierge:CorpusSyncEnabled=false)");
            return;
        }
        var interval = TimeSpan.FromMinutes(Math.Max(1, config.GetValue("Concierge:CorpusSyncMinutes", 15)));
        // Lệch nhịp khỏi boot burst — không đua với warmup khác.
        await Task.Delay(TimeSpan.FromSeconds(45), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await SyncOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Platform corpus sync cycle failed — retry next interval");
            }
            await Task.Delay(interval, stoppingToken);
        }
    }

    private async Task SyncOnceAsync(CancellationToken ct)
    {
        if (!forwarder.IsEnabled || !forwarder.IngestConfigured) return;

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IVanAnDbContext>();

        // Mirror rules của TenantSearchService: Active|Pending, IgnoreQueryFilters (public data).
        var tenants = await db.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.Status == TenantStatus.Active || t.Status == TenantStatus.Pending)
            .ToListAsync(ct);
        var featured = await db.FeaturedProducts
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(f => f.IsActive)
            .ToListAsync(ct);
        var tenantById = tenants.ToDictionary(t => t.Id);

        var items = new List<PlatformCorpusItem>();
        foreach (var t in tenants)
        {
            // Pending → ẩn PII (cùng rule MapToStoreDto: không address).
            var desc = t.Status == TenantStatus.Pending ? null : t.Settings?.Address;
            items.Add(new PlatformCorpusItem(t.Id, t.Name, desc, 0m, null, null, null, true, "Cửa hàng"));
        }
        foreach (var f in featured)
        {
            var owner = f.TenantId != null && tenantById.TryGetValue(f.TenantId.Value, out var o) ? o.Name : null;
            items.Add(new PlatformCorpusItem(f.Id, f.DisplayName, f.DisplayDescription, f.DisplayPrice,
                null, null, null, true, owner));
        }

        // Content hash → stable idempotency: dữ liệu y nguyên = replay skip (không ghi lại).
        var hash = ContentHash(items);
        if (hash == _lastHash) return;

        var result = await forwarder.IngestPlatformCorpusAsync(
            items, $"pf-{hash[..8]}", $"platform-corpus-{hash[..16]}", ct);
        if (result?.StatusCode is >= 200 and < 300)
        {
            _lastHash = hash;
            logger.LogInformation("Platform corpus synced: {Count} items (hash {Hash})", items.Count, hash[..8]);
        }
        else
        {
            logger.LogWarning("Platform corpus ingest failed status={Status}",
                result?.StatusCode.ToString() ?? "unreachable");
        }
    }

    internal static string ContentHash(IReadOnlyList<PlatformCorpusItem> items)
    {
        var sb = new StringBuilder();
        foreach (var i in items.OrderBy(i => i.ProductId))
            sb.Append(i.ProductId).Append('|').Append(i.Name).Append('|').Append(i.Price)
                .Append('|').Append(i.Available).Append('|').Append(i.Description).Append(';');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }
}
