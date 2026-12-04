using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.SignalR;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services.Camera;

namespace VanAn.Gateway.Hubs;

/// <summary>
/// B1: hub cho edge agent trong LAN shop — outbound-only, auth bằng per-agent key
/// (query ?agentId=&key=, SHA256(key) so với KeyHash). Cloud → agent CHỈ gửi
/// CaptureRequest {correlationId, cameraId}; credential camera không qua hub.
/// </summary>
public class ParkingEdgeHub : Hub
{
    private readonly IParkingEdgeAgentRepository _agents;
    private readonly IEdgeCaptureDispatcher _dispatcher;
    private readonly ILogger<ParkingEdgeHub> _logger;

    public ParkingEdgeHub(
        IParkingEdgeAgentRepository agents,
        IEdgeCaptureDispatcher dispatcher,
        ILogger<ParkingEdgeHub> logger)
    {
        _agents = agents;
        _dispatcher = dispatcher;
        _logger = logger;
    }

    public override async Task OnConnectedAsync()
    {
        var http = Context.GetHttpContext();
        var agentIdRaw = http?.Request.Query["agentId"].ToString();
        var key = http?.Request.Query["key"].ToString();

        if (!Guid.TryParse(agentIdRaw, out var agentId) || string.IsNullOrEmpty(key))
        {
            _logger.LogWarning("Edge agent connect rejected: missing agentId/key conn={Conn}", Context.ConnectionId);
            Context.Abort();
            return;
        }

        var agent = await _agents.GetByIdAsync(agentId);
        var keyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

        if (agent is null || !agent.IsEnabled ||
            !string.Equals(agent.KeyHash, keyHash, StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning("Edge agent connect rejected: bad key/disabled agent={AgentId}", agentId);
            Context.Abort();
            return;
        }

        agent.Touch(DateTime.UtcNow);
        await _agents.SaveChangesAsync();
        _dispatcher.RegisterAgent(agent.TenantId.Value, Context.ConnectionId);
        Context.Items["tenantId"] = agent.TenantId.Value;
        _logger.LogInformation("Edge agent connected agent={AgentId} tenant={TenantId}",
            agentId, agent.TenantId.Value);
        await base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        _dispatcher.UnregisterAgent(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }

    /// <summary>Agent heartbeat 30s → cập nhật LastSeenAt.</summary>
    public async Task Heartbeat()
    {
        var agentIdRaw = Context.GetHttpContext()?.Request.Query["agentId"].ToString();
        if (Guid.TryParse(agentIdRaw, out var agentId))
        {
            var agent = await _agents.GetByIdAsync(agentId);
            if (agent is not null)
            {
                agent.Touch(DateTime.UtcNow);
                await _agents.SaveChangesAsync();
            }
        }
    }

    /// <summary>Agent trả kết quả capture → dispatcher complete pending request.</summary>
    public void CaptureResponse(EdgeCaptureResponse response)
    {
        _dispatcher.CompleteResponse(response);
    }

    /// <summary>D2: agent trả clip metadata (video đã PUT thẳng R2) → complete pending.</summary>
    public void ClipResponse(EdgeClipResponse response)
    {
        _dispatcher.CompleteClipResponse(response);
    }
}
