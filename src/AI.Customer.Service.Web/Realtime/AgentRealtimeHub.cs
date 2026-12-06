using System.Security.Claims;
using AI.Customer.Service.Common;
using AI.Customer.Service.Domain.Models;
using AI.Customer.Service.Service;
using AI.Customer.Service.Web.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using AuthenticationOptions = AI.Customer.Service.Web.Security.AuthenticationOptions;

namespace AI.Customer.Service.Web.Realtime;

/// <summary>
/// 客服实时 Hub，只发无会话标识的刷新提示，具体数据仍由 HTTP API 授权读取。
/// </summary>
/// <param name="scopes">
/// 为每次连接创建独立权限作用域。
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
public sealed class AgentRealtimeHub(IServiceScopeFactory scopes, IRealtimeSubscriptionRegistry registry,
    IOptions<AuthenticationOptions> authentication, RealtimeInstanceIdentity instance, TimeProvider clock) : Hub
{
    /// <summary>
    /// 校验客服账号和助手成员关系后加入服务端生成的助手组。
    /// </summary>
    public override async Task OnConnectedAsync()
    {
        var principal = Context.User ?? throw BusinessException.Forbidden();
        var accountId = principal.FindFirstValue(authentication.Value.AccountClaim);
        var assistantConfigId = Context.GetHttpContext()?.Request.Query["assistantConfigId"].ToString();
        var actor = new Actor(Guard.Text(accountId, "认证账号"), Context.ConnectionId);
        assistantConfigId = Guard.Text(assistantConfigId, "助手");
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AccessService>().RequireAgentAsync(actor, assistantConfigId, Context.ConnectionAborted);
        var now = clock.GetUtcNow();
        var value = new RealtimeConnection(Context.ConnectionId, "agent", instance.Value, actor.AccountId,
            assistantConfigId, null, false, now, now.AddSeconds(90));
        await registry.AddAsync(value, Context.ConnectionAborted);
        try
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, RealtimeHubGroups.AgentAssistant(assistantConfigId), Context.ConnectionAborted);
            await base.OnConnectedAsync();
        }
        catch
        {
            await registry.RemoveAsync(Context.ConnectionId, CancellationToken.None);
            throw;
        }
    }

    /// <summary>
    /// 断开客服连接时清除服务端组和跨实例授权索引。
    /// </summary>
    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var assistant = await registry.FindAsync(Context.ConnectionId, CancellationToken.None);
        if (assistant is not null)
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, RealtimeHubGroups.AgentAssistant(assistant.AssistantConfigId));
        }
        await registry.RemoveAsync(Context.ConnectionId, CancellationToken.None);
        await base.OnDisconnectedAsync(exception);
    }
}
