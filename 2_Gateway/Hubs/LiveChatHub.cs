using Microsoft.AspNetCore.SignalR;

namespace VanAn.Gateway.Hubs;

/// <summary>
/// LIVESTREAM W3 (SRS G2/D9): live chat subscription hub at <c>/hubs/live-chat</c>.
///
/// Read-only group join — KHÔNG gate identity (guest chỉ xem được chat; D9). Khác
/// MessagingHub (bắt buộc identity ngay OnConnected → loại hết guest): ở đây ai cũng
/// <c>JoinLive</c> để nhận broadcast. Hướng ghi (POST /api/livestreams/{id}/chat) mới
/// là chỗ kiểm tra logged-in — hub này chỉ chở subscription, giống pattern "messages
/// over HTTP, hub carries the subscription" của MessagingHub.
/// </summary>
public class LiveChatHub(ILogger<LiveChatHub> logger) : Hub
{
    private readonly ILogger<LiveChatHub> _logger = logger;

    public static string GroupName(Guid streamId) => $"live_{streamId}";

    /// <summary>Viewer join group nhận chat + pinned-items update. Id format check chặt.</summary>
    public async Task JoinLive(string streamId)
    {
        if (!Guid.TryParse(streamId, out var id))
            throw new HubException("streamId không hợp lệ");
        await Groups.AddToGroupAsync(Context.ConnectionId, GroupName(id));
    }

    public Task LeaveLive(string streamId)
        => Guid.TryParse(streamId, out var id)
            ? Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(id))
            : Task.CompletedTask;
}
