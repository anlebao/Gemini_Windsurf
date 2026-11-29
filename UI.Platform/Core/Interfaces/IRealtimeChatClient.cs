using VanAn.UI.Platform.Realtime;

namespace VanAn.UI.Platform.Core.Interfaces;

/// <summary>
/// Realtime Platform P4 (UI-1): subject-agnostic chat client for UI Platform components.
///
/// Implementations talk to the Gateway generic surface (<c>/api/realtime/conversations/*</c>) and
/// must accept a customer token OR a guest device id (P1 D6 — guests chat by device identity).
/// The subject is a string on purpose ("Order", "Shop", ...): it round-trips 1:1 with the server's
/// <c>RealtimeSubjectType</c> enum name and is what the component renders into SignalR group names.
/// </summary>
public interface IRealtimeChatClient
{
    /// <summary>GET /api/realtime/conversations/{subjectType}/{subjectId} — history, oldest first.</summary>
    /// <param name="peerId">Shop threads are per-customer (2026-11-13): staff pass the
    /// customer/guest participant id of the thread; ignored for customer/guest callers.</param>
    Task<RealtimeChatHistoryResult> GetHistoryAsync(
        string subjectType,
        Guid subjectId,
        string? customerToken,
        Guid? customerDeviceId,
        int take = 100,
        string? staffToken = null,
        Guid? peerId = null,
        CancellationToken ct = default);

    /// <summary>POST /api/realtime/conversations/messages — send a message to a subject's conversation.</summary>
    /// <param name="peerId">See <see cref="GetHistoryAsync"/>.</param>
    /// <param name="aiSessionId">I3 handoff bridge: AI chat session id when the customer came from
    /// an AI surface — the created conversation links back via ExternalRef="ai-session:{sid}".</param>
    Task<RealtimeSendResult> SendMessageAsync(
        string subjectType,
        Guid subjectId,
        string content,
        string? customerToken,
        Guid? customerDeviceId,
        string? staffToken = null,
        Guid? peerId = null,
        string? aiSessionId = null,
        CancellationToken ct = default);
}
