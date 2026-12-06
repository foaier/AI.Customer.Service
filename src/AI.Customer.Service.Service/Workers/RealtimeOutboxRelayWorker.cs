using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AI.Customer.Service.Service.Workers;

/// <summary>
/// 持续唤醒 Outbox 发布器；消息代理断开时保留事件并继续恢复。
/// </summary>
/// <param name="scopes">
/// 为每个批次创建独立事务作用域。
/// </param>
/// <param name="logger">
/// Relay 级异常日志。
/// </param>
public sealed class RealtimeOutboxRelayWorker(IServiceScopeFactory scopes, ILogger<RealtimeOutboxRelayWorker> logger) : BackgroundService
{
    /// <summary>
    /// 按一秒节拍处理有界 Outbox 批次，异常不终止后续恢复。
    /// </summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<RealtimeOutboxProcessor>().RunOnceAsync(stoppingToken);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError("实时 Outbox 扫描失败 Failure={Failure}", error.GetType().Name);
            }
        }
    }
}
