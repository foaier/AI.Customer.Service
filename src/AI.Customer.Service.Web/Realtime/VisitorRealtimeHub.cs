using System.Security.Claims;
using AI.Customer.Service.Common;
using AI.Customer.Service.Domain.Models;
using AI.Customer.Service.Service;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;

namespace AI.Customer.Service.Web.Realtime;

/// <summary>
/// 访客实时 Hub 仅订阅签名票据中的一个会话，事件不包含消息正文。
/// </summary>
/// <param name="scopes">
/// 为每次连接创建独立会话权限作用域。
/// </param>
/// <param name="registry">
/// 跨实例授权连接目录。
/// </param>
/// <param name="authentication">
/// 可信账号声明配置。
/// </param>
/// <param name="instance">
/// 当前 Web 进程标识。
/// </param>
/// <param name="clock">
/// UTC 过期时钟。
/// </param>
[Authorize]
public sealed class VisitorRealtimeHub(IServiceScopeFactory scopes, IRealtimeSubscriptionRegistry registry,
    IOptions<AI.Customer.Service.Web.Security.AuthenticationOptions> authentication, RealtimeInstanceIdentity instance, TimeProvider clock) : Hub
{
    /// <summary>
    /// 复核签名票据绑定的会话后加入服务端生成的会话组。
    /// </summary>
    public override async Task OnConnectedAsync()
    {
        var principal = Context.User ?? throw BusinessException.Forbidden();
        var accountId = principal.FindFirstValue(authentication.Value.AccountClaim);
        var conversationId = principal.FindFirstValue("conversation_id");
        var assistantConfigId = principal.FindFirstValue("assistant_config_id");
        var guest = string.Equals(principal.FindFirstValue("realtime_guest"), "true", StringComparison.Ordinal);
        var actor = new Actor(Guard.Text(accountId, "认证账号"), Context.ConnectionId, guest ? Guard.Text(conversationId, "会话") : null);
        conversationId = Guard.Text(conversationId, "会话");
        assistantConfigId = Guard.Text(assistantConfigId, "助手");
        await using var scope = scopes.CreateAsyncScope();
        var access = scope.ServiceProvider.GetRequiredService<AccessService>();
        var current = await access.VisitorAsync(actor, conversationId, Context.ConnectionAborted);
        if (current.AssistantConfigId != assistantConfigId) throw BusinessException.Forbidden("实时票据助手范围已失效");
        if (!guest) await access.RequireAccountAsync(actor, Context.ConnectionAborted);

        var now = clock.GetUtcNow();
        var value = new RealtimeConnection(Context.ConnectionId, "visitor", instance.Value, actor.AccountId,
            assistantConfigId, conversationId, guest, now, now.AddSeconds(90));
        await registry.AddAsync(value, Context.ConnectionAborted);
        try
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, RealtimeHubGroups.VisitorConversation(conversationId), Context.ConnectionAborted);
            await base.OnConnectedAsync();
        }
        catch
        {
            await registry.RemoveAsync(Context.ConnectionId, CancellationToken.None);
            throw;
        }
    }

    /// <summary>
    /// 断开访客连接时清除会话组和跨实例授权索引。
    /// </summary>
    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var visitor = await registry.FindAsync(Context.ConnectionId, CancellationToken.None);
        if (visitor?.ConversationId is not null)
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, RealtimeHubGroups.VisitorConversation(visitor.ConversationId));
        }
        await registry.RemoveAsync(Context.ConnectionId, CancellationToken.None);
        await base.OnDisconnectedAsync(exception);
    }
}
