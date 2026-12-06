using AI.Customer.Service.Common;
using AI.Customer.Service.Domain.Models;
using AI.Customer.Service.Service;
using Microsoft.AspNetCore.SignalR;

namespace AI.Customer.Service.Web.Realtime;

/// <summary>
/// 按当前业务授权把 RabbitMQ 刷新事件投递到有效连接，不广播会话标识或正文。
/// </summary>
/// <param name="registry">
/// 当前有效连接及权限索引。
/// </param>
/// <param name="access">
/// 发布时的业务权限复核。
/// </param>
/// <param name="agents">
/// 客服 Hub 连接。
/// </param>
/// <param name="visitors">
/// 访客 Hub 连接。
/// </param>
public sealed class RealtimeSignalRDispatcher(IRealtimeSubscriptionRegistry registry, AccessService access,
    IHubContext<AgentRealtimeHub> agents, IHubContext<VisitorRealtimeHub> visitors)
{
    /// <summary>
    /// 为每个目标连接复核当前权限，再投递不携带业务标识的刷新提示。
    /// </summary>
    public async Task DispatchAsync(RealtimeEvent value, CancellationToken ct)
    {
        var agentSubscriptions = await registry.AgentsAsync(value.AssistantConfigId, ct);
        var agentConnections = new List<string>(agentSubscriptions.Count);
        foreach (var subscription in agentSubscriptions)
        {
            try
            {
                await access.RequireAgentAsync(new(subscription.AccountId, Guard.Id("realtime")), subscription.AssistantConfigId, ct);
                agentConnections.Add(subscription.ConnectionId);
            }
            catch (BusinessException error) when (error.StatusCode is 401 or 403)
            {
                await RevokeAsync(subscription, ct);
            }
        }
        if (agentConnections.Count > 0)
        {
            await agents.Clients.Clients(agentConnections).SendAsync("InboxChanged", value.EventId, ct);
        }

        if (value.ConversationId is null) return;
        var visitorSubscriptions = await registry.VisitorsAsync(value.ConversationId, ct);
        var visitorConnections = new List<string>(visitorSubscriptions.Count);
        foreach (var subscription in visitorSubscriptions)
        {
            try
            {
                var actor = new Actor(subscription.AccountId, Guard.Id("realtime"), subscription.Guest ? subscription.ConversationId : null);
                var scope = await access.VisitorAsync(actor, value.ConversationId, ct);
                if (scope.AssistantConfigId != subscription.AssistantConfigId)
                    throw BusinessException.Forbidden("实时订阅助手范围已失效");
                if (!subscription.Guest) await access.RequireAccountAsync(actor, ct);
                visitorConnections.Add(subscription.ConnectionId);
            }
            catch (BusinessException error) when (error.StatusCode is 401 or 403)
            {
                await RevokeAsync(subscription, ct);
            }
        }
        if (visitorConnections.Count > 0)
        {
            await visitors.Clients.Clients(visitorConnections).SendAsync("ConversationChanged", value.EventId, ct);
        }
    }

    /// <summary>
    /// 移除失效连接的组成员资格并删除跨实例授权索引。
    /// </summary>
    public async Task RevokeAsync(RealtimeConnection value, CancellationToken ct)
    {
        if (value.Hub == "agent")
        {
            await agents.Clients.Client(value.ConnectionId).SendAsync("AccessRevoked", cancellationToken: ct);
            await agents.Groups.RemoveFromGroupAsync(value.ConnectionId, RealtimeHubGroups.AgentAssistant(value.AssistantConfigId), ct);
        }
        else if (value.ConversationId is not null)
        {
            await visitors.Clients.Client(value.ConnectionId).SendAsync("AccessRevoked", cancellationToken: ct);
            await visitors.Groups.RemoveFromGroupAsync(value.ConnectionId, RealtimeHubGroups.VisitorConversation(value.ConversationId), ct);
        }
        await registry.RemoveAsync(value.ConnectionId, ct);
    }
}
