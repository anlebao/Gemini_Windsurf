using System.Collections.Concurrent;
using VanAn.Shared.DTOs;

namespace VanAn.CoreHub.Services;

/// <summary>
/// LIVESTREAM W3 (SRS G2 — chat): in-memory ring buffer 50 tin/phiên — ephemeral,
/// KHÔNG persist (live chat không cần audit/durable; mất khi gateway restart là chấp
/// nhận được vì phiên live cũng ephemeral).
/// DI: Singleton (shared state xuyên scoped requests). Thread-safe ConcurrentQueue.
/// </summary>
public interface ILiveChatService
{
    /// <summary>Append tin vào ring (tối đa RingSize). Trả message đã chuẩn hoá.</summary>
    LiveChatMessage Append(Guid streamId, Guid senderId, string senderName, string text);

    /// <summary>Spam guard: 1 tin / 2s / sender. Trả false nếu đang trong cooldown.</summary>
    bool TryThrottle(Guid senderId);

    /// <summary>50 tin gần nhất, cũ → mới.</summary>
    IReadOnlyList<LiveChatMessage> GetRecent(Guid streamId);

    /// <summary>W5 viewer count: connection join group → số viewer hiện tại.
    /// (mediamtx /v3/hlsmuxers KHÔNG đếm được HLS viewer — stateless HTTP; đếm hub
    /// connection chính xác hơn: 1 tab đang xem = 1 connection.)</summary>
    int TrackJoin(Guid streamId, string connectionId);

    /// <summary>Connection rời/ngắt → (stream vừa rời, viewer còn lại); null nếu không track.</summary>
    (Guid? StreamId, int Count) TrackLeave(string connectionId);

    int GetViewerCount(Guid streamId);

    /// <summary>Peak viewer trong đời phiên (cho ViewerPeak khi end).</summary>
    int GetViewerPeak(Guid streamId);
}

public class LiveChatService : ILiveChatService
{
    public const int RingSize = 50;
    public const int MaxTextLength = 280;
    public const int MaxNameLength = 60;

    private readonly ConcurrentDictionary<Guid, ConcurrentQueue<LiveChatMessage>> _buffers = new();
    private readonly ConcurrentDictionary<Guid, DateTime> _lastSend = new();
    // W5 viewer count: streamId → set connectionIds; connId → streamId (leave lookup)
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<string, byte>> _viewers = new();
    private readonly ConcurrentDictionary<string, Guid> _connToStream = new();
    private readonly ConcurrentDictionary<Guid, int> _peaks = new();

    public bool TryThrottle(Guid senderId)
    {
        var now = DateTime.UtcNow;
        var last = _lastSend.GetOrAdd(senderId, DateTime.MinValue);
        if ((now - last).TotalSeconds < 2) return false;
        _lastSend[senderId] = now;
        return true;
    }

    public LiveChatMessage Append(Guid streamId, Guid senderId, string senderName, string text)
    {
        var queue = _buffers.GetOrAdd(streamId, _ => new ConcurrentQueue<LiveChatMessage>());
        var msg = new LiveChatMessage(
            Guid.NewGuid(), streamId, senderId,
            Truncate(senderName.Trim(), MaxNameLength),
            Truncate(text.Trim(), MaxTextLength),
            DateTime.UtcNow);
        queue.Enqueue(msg);
        while (queue.Count > RingSize && queue.TryDequeue(out _)) { }
        return msg;
    }

    public IReadOnlyList<LiveChatMessage> GetRecent(Guid streamId)
        => _buffers.TryGetValue(streamId, out var queue) ? queue.ToArray() : [];

    public int TrackJoin(Guid streamId, string connectionId)
    {
        // reconnect sang stream khác → gỡ khỏi stream cũ trước
        if (_connToStream.TryGetValue(connectionId, out var prev) && prev != streamId)
            TrackLeave(connectionId);
        _connToStream[connectionId] = streamId;
        var set = _viewers.GetOrAdd(streamId, _ => new ConcurrentDictionary<string, byte>());
        set[connectionId] = 1;
        _peaks.AddOrUpdate(streamId, set.Count, (_, peak) => Math.Max(peak, set.Count));
        return set.Count;
    }

    public (Guid? StreamId, int Count) TrackLeave(string connectionId)
    {
        if (!_connToStream.TryRemove(connectionId, out var streamId)) return (null, 0);
        if (_viewers.TryGetValue(streamId, out var set))
        {
            set.TryRemove(connectionId, out _);
            return (streamId, set.Count);
        }
        return (streamId, 0);
    }

    public int GetViewerCount(Guid streamId)
        => _viewers.TryGetValue(streamId, out var set) ? set.Count : 0;

    public int GetViewerPeak(Guid streamId)
        => _peaks.TryGetValue(streamId, out var p) ? p : 0;

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}
