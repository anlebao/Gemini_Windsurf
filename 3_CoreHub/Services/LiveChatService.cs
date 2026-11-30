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
}

public class LiveChatService : ILiveChatService
{
    public const int RingSize = 50;
    public const int MaxTextLength = 280;
    public const int MaxNameLength = 60;

    private readonly ConcurrentDictionary<Guid, ConcurrentQueue<LiveChatMessage>> _buffers = new();
    private readonly ConcurrentDictionary<Guid, DateTime> _lastSend = new();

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

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}
