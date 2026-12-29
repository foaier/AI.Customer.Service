using AI.Customer.Service.Common;
using AI.Customer.Service.Domain.Models;
using AI.Customer.Service.Service;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;

namespace AI.Customer.Service.Web.Realtime;

/// <summary>
/// 按当前业务授权把 RabbitMQ 刷新事件投递到有效连接，不广播会话标识或正文。
/// </summary>
/// <param name="registry">
/// 当前有效连接及权限索引。
/// </param>
/// <param name="scopes">
/// 为并发权限复核创建独立数据库作用域。
/// </param>
/// <param name="agents">
/// 客服 Hub 连接。
/// </param>
/// <param name="visitors">
/// 访客 Hub 连接。
/// </param>
public sealed class RealtimeSignalRDispatcher(IRealtimeSubscriptionRegistry registry, IServiceScopeFactory scopes,
    IHubContext<AgentRealtimeHub> agents, IHubContext<VisitorRealtimeHub> visitors)
{
    /// <summary>
    /// 同一事件按账号合并权限复核，最多并发八个独立作用域，复核通过后投递刷新提示。
    /// </summary>
    public async Task DispatchAsync(RealtimeEvent value, CancellationToken ct)
    {
        var subscriptions = (await registry.AgentsAsync(value.AssistantConfigId, ct)).ToList();
        if (value.ConversationId is not null)
            subscriptions.AddRange(await registry.VisitorsAsync(value.ConversationId, ct));
        var accounts = subscriptions.Where(subscription => !subscription.Suspended)
            .GroupBy(subscription => (subscription.AccountId, subscription.Guest));
        await Parallel.ForEachAsync(accounts, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct }, async (account, token) =>
        {
            await using var scope = scopes.CreateAsyncScope();
            var access = scope.ServiceProvider.GetRequiredService<AccessService>();
            try
            {
                if (!account.Key.Guest)
                    await access.RequireAccountAsync(new(account.Key.AccountId, Guard.Id("realtime")), token);
            }
            catch (BusinessException error) when (error.StatusCode is 401 or 403)
            {
                foreach (var subscription in account) await RevokeAsync(subscription, token);
                return;
            }
            foreach (var targets in account.GroupBy(subscription => (subscription.Hub, subscription.AssistantConfigId, subscription.ConversationId)))
            {
                try
                {
                    var first = targets.First();
                    var actor = new Actor(first.AccountId, Guard.Id("realtime"), first.Guest ? first.ConversationId : null);
                    if (first.Hub == "agent")
                    {
                        access.RequireAssistant(first.AssistantConfigId);
                        _ = await access.GroupsAsync(actor, token);
                    }
                    else
                    {
                        var visitorScope = await access.VisitorAsync(actor, first.ConversationId!, token);
                        if (visitorScope.AssistantConfigId != first.AssistantConfigId)
                            throw BusinessException.Forbidden("实时订阅助手范围已失效");
                    }
                    var ids = targets.Select(subscription => subscription.ConnectionId).ToArray();
                    if (first.Hub == "agent") await agents.Clients.Clients(ids).SendAsync("InboxChanged", value.EventId, token);
                    else await visitors.Clients.Clients(ids).SendAsync("ConversationChanged", value.EventId, token);
                }
                catch (BusinessException error) when (error.StatusCode is 401 or 403)
                {
                    foreach (var subscription in targets) await RevokeAsync(subscription, token);
                }
            }
        });
    }

    /// <summary>
    /// 权限复核恢复后通知客户端补读故障期间的持久状态和消息。
    /// </summary>
    public Task NotifyRecoveredAsync(RealtimeConnection value, CancellationToken ct) => value.Hub == "agent"
        ? agents.Clients.Client(value.ConnectionId).SendAsync("InboxChanged", Guard.Id("recovered"), ct)
        : visitors.Clients.Client(value.ConnectionId).SendAsync("ConversationChanged", Guard.Id("recovered"), ct);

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
