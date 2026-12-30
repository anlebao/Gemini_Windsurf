using Microsoft.AspNetCore.SignalR;
using VanAn.CoreHub.Services;

namespace VanAn.Gateway.Hubs;

/// <summary>
/// LIVESTREAM W3 (SRS G2/D9): live chat subscription hub at <c>/hubs/live-chat</c>.
///
/// Read-only group join — KHÔNG gate identity (guest chỉ xem được chat; D9). Khác
/// MessagingHub (bắt buộc identity ngay OnConnected → loại hết guest): ở đây ai cũng
/// <c>JoinLive</c> để nhận broadcast. Hướng ghi (POST /api/livestreams/{id}/chat) mới
/// là chỗ kiểm tra logged-in — hub này chỉ chở subscription, giống pattern "messages
/// over HTTP, hub carries the subscription" của MessagingHub.
///
/// No-identity-gate là INTENTIONAL (comms-matrix card #4, gap G5): guest viewer phải
/// xem được chat stream public mà không cần tài khoản — đây là kênh marketing/convert
/// khách vãng lai; ghi chat vẫn enforce đăng nhập ở HTTP nên surface abuse chỉ là đọc
/// broadcast vốn đã public. ĐỪNG thêm identity requirement ở đây (phá UX guest D9).
/// Bù lại, <c>JoinLive</c> verify stream tồn tại + global switch ON qua
/// <see cref="ILivestreamService.IsViewableAsync"/> — chặn join GUID bịa / enumerate
/// group của stream không tồn tại.
///
/// W5: join/leave cũng là nguồn <b>viewer count</b> (mediamtx API không đếm được HLS
/// viewer — stateless HTTP) → broadcast "ViewerCount" cho cả group mỗi thay đổi.
/// </summary>
public class LiveChatHub(ILiveChatService chat, ILivestreamService livestreams, ILogger<LiveChatHub> logger) : Hub
{
    public static string GroupName(Guid streamId) => $"live_{streamId}";

    /// <summary>Viewer join group nhận chat + pinned-items + viewer-count update.
    /// Deny khi stream không tồn tại / global livestream OFF (comms-matrix card #4).</summary>
    public async Task JoinLive(string streamId)
    {
        if (!Guid.TryParse(streamId, out var id))
            throw new HubException("streamId không hợp lệ");
        if (!await livestreams.IsViewableAsync(id, Context.ConnectionAborted))
            throw new HubException("Stream không tồn tại hoặc không khả dụng.");
        await Groups.AddToGroupAsync(Context.ConnectionId, GroupName(id));
        var count = chat.TrackJoin(id, Context.ConnectionId);
        await Clients.Group(GroupName(id)).SendAsync("ViewerCount", count);
    }

    public async Task LeaveLive(string streamId)
    {
        if (!Guid.TryParse(streamId, out var id)) return;
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(id));
        var (_, count) = chat.TrackLeave(Context.ConnectionId);
        await Clients.Group(GroupName(id)).SendAsync("ViewerCount", count);
    }

    /// <summary>Tab đóng/mất kết nối — gỡ khỏi counter + broadcast count mới cho
    /// group cũ (SignalR tự gỡ group membership nhưng service phải gỡ thủ công).</summary>
    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var (streamId, count) = chat.TrackLeave(Context.ConnectionId);
        if (streamId.HasValue)
            await Clients.Group(GroupName(streamId.Value)).SendAsync("ViewerCount", count);
        await base.OnDisconnectedAsync(exception);
    }
}
