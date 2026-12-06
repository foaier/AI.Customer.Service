using AI.Customer.Service.Common;
using AI.Customer.Service.Domain.Models;
using AI.Customer.Service.Domain.Ports;
using Microsoft.Extensions.Logging;

namespace AI.Customer.Service.Service;

/// <summary>
/// 使用持久租约发布实时 Outbox，代理故障时按指数退避恢复。
/// </summary>
/// <param name="outbox">
/// 实时事件持久仓储。
/// </param>
/// <param name="transactions">
/// 原子领取和确认事务。
/// </param>
/// <param name="publisher">
/// RabbitMQ publisher-confirm 适配器。
/// </param>
/// <param name="clock">
/// 本地业务时钟。
/// </param>
/// <param name="logger">
/// 仅记录事件引用与失败类型。
/// </param>
public sealed class RealtimeOutboxProcessor(IRealtimeOutboxRepository outbox, IUnitOfWork transactions,
    IRealtimeEventPublisher publisher, TimeProvider clock, ILogger<RealtimeOutboxProcessor> logger)
{
    /// <summary>
    /// 领取最多一百个到期事件，网络发布始终位于数据库事务之外。
    /// </summary>
    public async Task RunOnceAsync(CancellationToken ct)
    {
        var now = clock.GetLocalNow().LocalDateTime;
        var due = await outbox.DueAsync(now, 100, ct);
        foreach (var candidate in due)
        {
            var lease = await ClaimAsync(candidate.Id, ct);
            if (lease is null) continue;
            try
            {
                await publisher.PublishAsync(new(lease.Id, lease.EventType, lease.ConversationId, lease.AssistantConfigId, lease.CreatedAt), ct);
                await CompleteAsync(lease, null, ct);
            }
            catch (Exception error) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("实时 Outbox 待恢复 EventId={EventId} Failure={Failure}", lease.Id, error.GetType().Name);
                await CompleteAsync(lease, error.GetType().Name, ct);
            }
        }
    }

    /// <summary>
    /// 在串行化短事务内领取一条尚未确认的事件。
    /// </summary>
    private Task<RealtimeOutbox?> ClaimAsync(string id, CancellationToken ct) => transactions.ExecuteAsync(async () =>
    {
        var value = await outbox.FindAsync(id, ct);
        var now = clock.GetLocalNow().LocalDateTime;
        if (value is null || value.PublishedAt is not null || value.DueAt > now || value.LeaseUntil > now) return null;
        value.LeaseId = Guard.Id("realtime_lease");
        value.LeaseUntil = now.AddSeconds(30);
        value.Attempts++;
        value.Version++;
        return value;
    }, ct);

    /// <summary>
    /// 仅当前租约能确认成功或释放失败事件并安排下次尝试。
    /// </summary>
    private Task CompleteAsync(RealtimeOutbox lease, string? failure, CancellationToken ct) => transactions.ExecuteAsync<bool>(async () =>
    {
        var value = await outbox.FindAsync(lease.Id, ct);
        if (value is null || value.LeaseId != lease.LeaseId) return false;
        var now = clock.GetLocalNow().LocalDateTime;
        value.PublishedAt = failure is null ? now : null;
        value.LastFailure = failure;
        value.LeaseId = null;
        value.LeaseUntil = null;
        value.DueAt = now.AddSeconds(Math.Min(60, Math.Pow(2, Math.Min(value.Attempts, 6))));
        value.Version++;
        return true;
    }, ct);
}
