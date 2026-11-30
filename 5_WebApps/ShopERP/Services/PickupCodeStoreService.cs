using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using VanAn.ShopERP.Infrastructure;

namespace VanAn.ShopERP.Services;

/// <summary>
/// CAFE TAKE-AWAY W2 (W3-1 D1): mã lấy đồ mirror trong ShopERP SQLite — đọc từ NATS payload
/// PickupCode (Gateway sinh) để seller board hiển thị. Bảng app-layer tạo bằng raw DDL
/// idempotent (pattern metering EnsureP7Schema) — tránh EF migration drift. Upsert idempotent
/// (payload retry không đè mã cũ).
/// </summary>
public class PickupCodeStoreService(ShopERPDbContext db, VanAn.CoreHub.Infrastructure.Messaging.IOutboxRepository? outbox = null)
{
    private static readonly string[] Ddl =
    [
        "CREATE TABLE IF NOT EXISTS pickup_codes (order_id TEXT PRIMARY KEY, code TEXT NOT NULL, created_at TEXT NOT NULL)"
    ];

    public async Task EnsureSchemaAsync(CancellationToken ct = default)
    {
        foreach (var sql in Ddl)
        {
            await db.Database.ExecuteSqlRawAsync(sql, ct);
        }
    }

    public async Task UpsertAsync(Guid orderId, string code, CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct);
        await db.Database.ExecuteSqlRawAsync(
            "INSERT OR IGNORE INTO pickup_codes (order_id, code, created_at) VALUES ({0}, {1}, {2})",
            orderId.ToString(), code, DateTime.UtcNow.ToString("o"));
    }

    public async Task<string?> GetAsync(Guid orderId, CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct);
        await using var cmd = db.Database.GetDbConnection().CreateCommand();
        cmd.CommandText = "SELECT code FROM pickup_codes WHERE order_id = $id";
        cmd.Parameters.Add(new SqliteParameter("$id", orderId.ToString()));
        if (db.Database.GetDbConnection().State != System.Data.ConnectionState.Open)
            await db.Database.GetDbConnection().OpenAsync(ct);
        var result = await cmd.ExecuteScalarAsync(ct);
        return result as string;
    }

    /// <summary>CAFE TAKE-AWAY FR-S3: staff chọn prep-minutes trên board → enqueue Outbox
    /// "OrderEtaSet" → NatsSyncWorker publish "vanan.shoperp.order.eta.set" → Gateway
    /// DataSyncSubscriber ghi PickupCodeRecords.EtaMinutes (PG) → Pickup Ticket hiện ETA.
    /// Fail-open: thiếu OutboxRepository chỉ log, không chặn thao tác bếp.</summary>
    public async Task EnqueueEtaAsync(Guid tenantId, Guid orderId, int minutes, CancellationToken ct = default)
    {
        if (outbox == null || minutes <= 0) return;
        var payload = System.Text.Json.JsonSerializer.Serialize(new
        {
            orderId,
            tenantId,
            etaMinutes = minutes,
            timestamp = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")
        });
        await outbox.EnqueueAsync(new VanAn.Shared.Domain.OutboxEvent(
            new VanAn.Shared.Domain.TenantId(tenantId),
            new VanAn.Shared.Domain.ElectronicInvoiceId(Guid.Empty),
            "OrderEtaSet",
            payload,
            correlationId: orderId), ct);
        // EnqueueAsync chỉ add vào change tracker — caller owns UoW (comment trên interface)
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>W2 (FR-S5): aging theo prep-time — &lt;×1 normal · ×1–×2 warn (vàng) · ≥×2 critical (đỏ).</summary>
public static class KitchenAgingHelper
{
    public static string AgingLevel(TimeSpan elapsed, int prepMinutes)
    {
        if (prepMinutes <= 0) prepMinutes = 10; // default
        double factor = elapsed.TotalMinutes / prepMinutes;
        return factor >= 2 ? "critical" : factor >= 1 ? "warn" : "normal";
    }
}