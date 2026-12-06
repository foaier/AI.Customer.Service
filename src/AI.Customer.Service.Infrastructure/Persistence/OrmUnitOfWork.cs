using System.Data;
using AI.Customer.Service.Common;
using AI.Customer.Service.Domain.Models;
using AI.Customer.Service.Domain.Ports;
using Microsoft.EntityFrameworkCore;

namespace AI.Customer.Service.Infrastructure.Persistence;

/// <summary>
/// 通过共享数据库事务保证聚合、回执和待投递事件原子提交。
/// </summary>
public sealed class OrmUnitOfWork(CustomerServiceDbContext db, TimeProvider clock) : IUnitOfWork
{
    /// <summary>
    /// 在串行化事务内执行本地业务并保存变更。
    /// </summary>
    public async Task<T> ExecuteAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException("禁止嵌套本地业务事务");
        }
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            var result = await action();
            RealtimeOutboxCollector.Capture(db, clock.GetLocalNow().LocalDateTime);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return result;
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            throw BusinessException.Conflict("并发写入冲突，请使用原请求键恢复结果");
        }
        catch
        {
            await transaction.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            throw;
        }
    }
}

/// <summary>
/// 从已完成的业务变更中生成不含正文的实时刷新事件。
/// </summary>
internal static class RealtimeOutboxCollector
{
    /// <summary>
    /// 每个事务最多为同一会话登记一个变化事件，并把全局配置变化合并为队列刷新事件。
    /// </summary>
    public static void Capture(CustomerServiceDbContext db, DateTime now)
    {
        var entries = db.ChangeTracker.Entries()
            .Where(x => x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .ToArray();
        var conversations = entries.Select(x => x.Entity).OfType<ConversationAggregate>()
            .Select(x => (x.ConversationId, x.AssistantConfigId))
            .Where(x => !string.IsNullOrWhiteSpace(x.ConversationId) && !string.IsNullOrWhiteSpace(x.AssistantConfigId))
            .Distinct()
            .ToArray();
        foreach (var (conversationId, assistantConfigId) in conversations)
        {
            db.Add(new RealtimeOutbox
            {
                Id = AI.Customer.Service.Common.Guard.Id("realtime"),
                EventType = "conversation.changed",
                ConversationId = conversationId,
                AssistantConfigId = assistantConfigId,
                CreatedAt = now,
                DueAt = now
            });
        }

        if (entries.Any(x => x.Entity is Availability or RoutingConfiguration))
        {
            db.Add(new RealtimeOutbox
            {
                Id = AI.Customer.Service.Common.Guard.Id("realtime"),
                EventType = "inbox.changed",
                CreatedAt = now,
                DueAt = now
            });
        }
    }
}
