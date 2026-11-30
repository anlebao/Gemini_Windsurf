using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;

namespace VanAn.CoreHub.Infrastructure.Entities;

/// <summary>
/// LIVESTREAM G3 (SRS FR-C1): control-plane record cho 1 phiên live bán hàng.
/// Stream key chỉ lưu SHA-256 hash (D3) — plaintext trả đúng 1 lần lúc mint.
/// Liveness lấy từ MediaMTX webhooks (D4), không tin client. Pinned items = JSON
/// snapshot ≤5 món (không FK Products — products sống ở ShopERP SQLite, client
/// gửi name+price snapshot giống checkout order items).
/// PG-only: ShopERPDbContext không map.
/// </summary>
public class LivestreamSessionEntity : BaseEntity
{
    /// <summary>SHA-256 hex của stream key `sk_*` — unique, tra cứu khi auth/publish hook.</summary>
    public string StreamKeyHash { get; private set; } = string.Empty;

    /// <summary>Tiêu đề hiển thị cho viewer (vd "Live buổi chiều — món mới").</summary>
    public string Title { get; private set; } = string.Empty;

    /// <summary>0=Created, 1=Live, 2=Ended — int rõ ràng hơn enum map.</summary>
    public int Status { get; private set; }

    /// <summary>Webhook onPublish set — bắt đầu tính phí live.minutes.</summary>
    public DateTime? PublishedAt { get; private set; }

    /// <summary>Webhook onUnpublish / seller End / watchdog set — chốt phí.</summary>
    public DateTime? EndedAt { get; private set; }

    /// <summary>Peak viewer (W5 điền từ mediamtx API — MVP 0).</summary>
    public int ViewerPeak { get; private set; }

    /// <summary>JSON array ≤5 {productId,name,price} — snapshot seller pin lúc live.</summary>
    public string? PinnedItemsJson { get; private set; }

    public const int StatusCreated = 0;
    public const int StatusLive = 1;
    public const int StatusEnded = 2;
    public const int MaxPinnedItems = 5;

    protected LivestreamSessionEntity() { } // EF

    public LivestreamSessionEntity(TenantId tenantId, string streamKeyHash, string title)
        : base(tenantId)
    {
        Id = Guid.NewGuid(); // UUIDv7 BaseEntity
        StreamKeyHash = streamKeyHash;
        Title = title;
        Status = StatusCreated;
    }

    /// <summary>D4: onPublish → Live. Idempotent — re-publish sau reconnect chỉ
    /// cập nhật lại PublishedAt nếu đang Created (không reset Ended).</summary>
    public void MarkLive(DateTime at)
    {
        if (Status != StatusCreated) return;
        Status = StatusLive;
        PublishedAt = at;
        UpdateAudit();
    }

    /// <summary>onUnpublish / seller End / watchdog → Ended. Idempotent.</summary>
    public void MarkEnded(DateTime at)
    {
        if (Status == StatusEnded) return;
        Status = StatusEnded;
        EndedAt = at;
        UpdateAudit();
    }

    /// <summary>Revoke: thay hash bằng key mới — key cũ chết ngay ở auth hook.</summary>
    public void RotateKey(string newKeyHash)
    {
        StreamKeyHash = newKeyHash;
        UpdateAudit();
    }

    public void SetPinnedItems(string? json)
    {
        PinnedItemsJson = json;
        UpdateAudit();
    }

    public void ReportViewerPeak(int viewers)
    {
        if (viewers <= ViewerPeak) return;
        ViewerPeak = viewers;
        UpdateAudit();
    }
}
