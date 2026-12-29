using AI.Customer.Service.Common;
using AI.Customer.Service.Domain.Models;
using AI.Customer.Service.Service;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AI.Customer.Service.Web.Realtime;

/// <summary>
/// 每三十秒复核本实例的 Hub 连接，权限撤销后移除连接订阅。
/// </summary>
/// <param name="scopes">
/// 为每条连接创建独立权限作用域。
/// </param>
/// <param name="registry">
/// 跨实例连接授权索引。
/// </param>
/// <param name="instance">
/// 当前 Web 进程标识。
/// </param>
/// <param name="clock">
/// UTC 过期时钟。
/// </param>
/// <param name="logger">
/// 只记录连接引用和失败类型。
/// </param>
public sealed class RealtimeConnectionMonitorWorker(IServiceScopeFactory scopes, IRealtimeSubscriptionRegistry registry,
    RealtimeInstanceIdentity instance, TimeProvider clock,
    ILogger<RealtimeConnectionMonitorWorker> logger) : BackgroundService
{
    /// <summary>
    /// 续租仍有权限的连接，失败时阻止后续敏感事件送达。
    /// </summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await RunOnceAsync(stoppingToken);
        }
    }

    /// <summary>
    /// 复核当前实例的连接授权并撤销已失效或无法安全复核的订阅。
    /// </summary>
    /// <param name="ct">
    /// 本轮检查的取消令牌。
    /// </param>
    public async Task RunOnceAsync(CancellationToken ct)
    {
        try
        {
            var connections = await registry.InstanceAsync(instance.Value, ct);
            await Parallel.ForEachAsync(connections, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct }, async (connection, token) =>
            {
                var currentConnection = connection;
                try
                {
                    if (currentConnection.Suspended || currentConnection.LastValidatedAt.AddSeconds(60) <= clock.GetUtcNow())
                    {
                        await ValidateAsync(currentConnection, token);
                        currentConnection = currentConnection with { LastValidatedAt = clock.GetUtcNow(), Suspended = false };
                    }
                    var current = currentConnection with { ExpiresAt = clock.GetUtcNow().AddSeconds(90) };
                    await registry.RefreshAsync(current, token);
                    if (connection.Suspended)
                    {
                        await using var scope = scopes.CreateAsyncScope();
                        await scope.ServiceProvider.GetRequiredService<RealtimeSignalRDispatcher>().NotifyRecoveredAsync(current, token);
                    }
                }
                catch (BusinessException error) when (error.StatusCode is 401 or 403)
                {
                    await RevokeAsync(currentConnection, token);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    logger.LogWarning("实时连接权限复核失败 ConnectionId={ConnectionId} Failure={Failure}", currentConnection.ConnectionId, error.GetType().Name);
                    await registry.RefreshAsync(currentConnection with { Suspended = true, ExpiresAt = clock.GetUtcNow().AddSeconds(90) }, token);
                }
            });
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogWarning("实时连接索引扫描失败 Failure={Failure}", error.GetType().Name);
        }
    }

    /// <summary>
    /// 重新核验客服账号/组关系或访客会话归属。
    /// </summary>
    private async Task ValidateAsync(RealtimeConnection connection, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var access = scope.ServiceProvider.GetRequiredService<AccessService>();
        var actor = new Actor(connection.AccountId, Guard.Id("realtime"), connection.Guest ? connection.ConversationId : null);
        if (connection.Hub == "agent")
        {
            await access.RequireAgentAsync(actor, connection.AssistantConfigId, ct);
            return;
        }
        var value = await access.VisitorAsync(actor, connection.ConversationId!, ct);
        if (value.AssistantConfigId != connection.AssistantConfigId)
            throw BusinessException.Forbidden("实时订阅助手范围已失效");
        if (!connection.Guest) await access.RequireAccountAsync(actor, ct);
    }

    /// <summary>
    /// 在新作用域内向连接发送撤销提示并移除服务端组。
    /// </summary>
    private async Task RevokeAsync(RealtimeConnection connection, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<RealtimeSignalRDispatcher>().RevokeAsync(connection, ct);
    }
}
