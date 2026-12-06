using AI.Customer.Service.Domain.Models;
using AI.Customer.Service.Domain.Ports;
using AI.Customer.Service.Infrastructure.Configuration;
using AI.Customer.Service.Infrastructure.Persistence;
using AI.Customer.Service.Service;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AI.Customer.Service.Tests;

/// <summary>
/// 验证实时刷新 Outbox 与业务事务共享数据库，并可在发布失败后可靠恢复。
/// </summary>
[TestClass]
public sealed class RealtimeOutboxTests
{
    /// <summary>
    /// 验证实时服务仅接受 RabbitMQ 4.4 及以上版本和 Redis 8.10 及以上版本。
    /// </summary>
    [TestMethod]
    public void RealtimeBrokerVersionPolicyRejectsUnsupportedVersions()
    {
        Assert.AreEqual(new Version(4, 4, 0), RealtimeServerVersionPolicy.RequireMinimumVersion(
            "RabbitMQ", "4.4.0", RealtimeServerVersionPolicy.RabbitMqMinimumVersion));
        Assert.AreEqual(new Version(8, 10, 1), RealtimeServerVersionPolicy.RequireMinimumVersion(
            "Redis", "8.10.1", RealtimeServerVersionPolicy.RedisMinimumVersion));
        Assert.ThrowsExactly<InvalidOperationException>(() => RealtimeServerVersionPolicy.RequireMinimumVersion(
            "RabbitMQ", "4.3.9", RealtimeServerVersionPolicy.RabbitMqMinimumVersion));
        Assert.ThrowsExactly<InvalidOperationException>(() => RealtimeServerVersionPolicy.RequireMinimumVersion(
            "Redis", "8.2.0", RealtimeServerVersionPolicy.RedisMinimumVersion));
        Assert.ThrowsExactly<InvalidOperationException>(() => RealtimeServerVersionPolicy.RequireMinimumVersion(
            "RabbitMQ", "unknown", RealtimeServerVersionPolicy.RabbitMqMinimumVersion));
    }

    /// <summary>
    /// 验证 SQLite 增量脚本创建预期 Outbox 列、索引及范围和尝试次数约束。
    /// </summary>
    [TestMethod]
    public async Task SqliteRealtimeOutboxMigrationCreatesCheckedTableAndIndex()
    {
        var repositoryRoot = FindRepositoryRoot();
        var migrationPath = Path.Combine(repositoryRoot, "data", "sql", "sqlite", "004_realtime_outbox.sql");
        var migration = await File.ReadAllTextAsync(migrationPath);
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using (var apply = connection.CreateCommand())
        {
            apply.CommandText = migration;
            await apply.ExecuteNonQueryAsync();
        }

        await using (var inspect = connection.CreateCommand())
        {
            inspect.CommandText = "SELECT COUNT(*) FROM pragma_table_info('cs_realtime_outbox') WHERE name IN ('id','event_type','conversation_id','assistant_config_id','created_at','due_at','lease_id','lease_until','attempts','published_at','last_failure','version')";
            Assert.AreEqual(12L, (long)(await inspect.ExecuteScalarAsync())!);
            inspect.CommandText = "SELECT COUNT(*) FROM pragma_index_info('IX_cs_realtime_outbox_published_at_due_at_created_at')";
            Assert.AreEqual(3L, (long)(await inspect.ExecuteScalarAsync())!);
        }

        Assert.IsTrue(await InsertAsync(connection, "valid", attempts: 0, version: 1));
        Assert.IsFalse(await InsertAsync(connection, "", attempts: 0, version: 1));
        Assert.IsFalse(await InsertAsync(connection, "invalid-attempts", attempts: -1, version: 1));
        Assert.IsFalse(await InsertAsync(connection, "invalid-version", attempts: 0, version: 0));
    }

    /// <summary>
    /// 验证业务回滚不留下事件，RabbitMQ 发布失败后 Outbox 能退避并重试成功。
    /// </summary>
    [TestMethod]
    public async Task OutboxRollbackAndPublisherRetryPreserveTransactionalDelivery()
    {
        await using var application = new TestApplication();
        using var visitor = application.Client();
        var conversationId = await TestApplication.SessionAsync(visitor);
        var originalCount = await ReadOutboxCountAsync(application, conversationId);
        Assert.AreEqual(1, originalCount);

        await using (var scope = application.Services.CreateAsyncScope())
        {
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var outbox = scope.ServiceProvider.GetRequiredService<IRealtimeOutboxRepository>();
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => unitOfWork.ExecuteAsync<int>(async () =>
            {
                outbox.Add(new RealtimeOutbox
                {
                    Id = "realtime_rolled_back",
                    EventType = "conversation.changed",
                    ConversationId = conversationId,
                    AssistantConfigId = "assistant-a",
                    CreatedAt = application.Clock.GetLocalNow().LocalDateTime,
                    DueAt = application.Clock.GetLocalNow().LocalDateTime
                });
                await Task.Yield();
                throw new InvalidOperationException("测试事务回滚");
            }, CancellationToken.None));
        }
        Assert.AreEqual(originalCount, await ReadOutboxCountAsync(application, conversationId));

        application.RealtimePublisher.FailuresRemaining = 1;
        await RunRelayAsync(application);
        var deferred = await ReadOutboxAsync(application, conversationId);
        Assert.IsNull(deferred.PublishedAt);
        Assert.AreEqual(1, deferred.Attempts);
        Assert.IsNull(deferred.LeaseId);

        application.Clock.Advance(TimeSpan.FromSeconds(3));
        await RunRelayAsync(application);
        var published = await ReadOutboxAsync(application, conversationId);
        Assert.IsNotNull(published.PublishedAt);
        Assert.AreEqual(2, published.Attempts);
        Assert.AreEqual(1, application.RealtimePublisher.Published.Count);
        Assert.AreEqual(conversationId, application.RealtimePublisher.Published.Single().ConversationId);
    }

    /// <summary>
    /// 在新作用域运行一次 Outbox Relay 处理周期。
    /// </summary>
    private static async Task RunRelayAsync(TestApplication application)
    {
        await using var scope = application.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<RealtimeOutboxProcessor>().RunOnceAsync(CancellationToken.None);
    }

    /// <summary>
    /// 查询指定会话关联的 Outbox 记录数。
    /// </summary>
    private static async Task<int> ReadOutboxCountAsync(TestApplication application, string conversationId)
    {
        await using var scope = application.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<CustomerServiceDbContext>().Set<RealtimeOutbox>()
            .CountAsync(value => value.ConversationId == conversationId);
    }

    /// <summary>
    /// 读取指定会话的唯一待发布事件。
    /// </summary>
    private static async Task<RealtimeOutbox> ReadOutboxAsync(TestApplication application, string conversationId)
    {
        await using var scope = application.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<CustomerServiceDbContext>().Set<RealtimeOutbox>()
            .AsNoTracking().SingleAsync(value => value.ConversationId == conversationId);
    }

    /// <summary>
    /// 在临时 SQLite 数据库中尝试写入一条 Outbox 记录。
    /// </summary>
    private static async Task<bool> InsertAsync(SqliteConnection connection, string id, int attempts, int version)
    {
        await using var insert = connection.CreateCommand();
        insert.CommandText = "INSERT INTO cs_realtime_outbox (id,event_type,conversation_id,assistant_config_id,created_at,due_at,lease_id,lease_until,attempts,published_at,last_failure,version) VALUES ($id,'conversation.changed',NULL,'assistant-a','2026-12-03T00:00:00','2026-12-03T00:00:00',NULL,NULL,$attempts,NULL,NULL,$version)";
        insert.Parameters.AddWithValue("$id", id);
        insert.Parameters.AddWithValue("$attempts", attempts);
        insert.Parameters.AddWithValue("$version", version);
        try
        {
            await insert.ExecuteNonQueryAsync();
            return true;
        }
        catch (SqliteException)
        {
            return false;
        }
    }

    /// <summary>
    /// 从当前测试程序集目录向上定位仓库根目录，避免依赖测试进程工作目录。
    /// </summary>
    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "data", "sql", "sqlite", "004_realtime_outbox.sql")))
                return directory.FullName;
        }
        throw new DirectoryNotFoundException("无法定位包含实时 Outbox SQLite 增量脚本的仓库目录");
    }
}
