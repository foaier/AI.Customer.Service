using System.Collections.Concurrent;
using System.Text.Json;
using StackExchange.Redis;

namespace AI.Customer.Service.Web.Realtime;

/// <summary>
/// 单个 Hub 连接的服务端授权范围索引，不保存任何认证令牌。
/// </summary>
/// <param name="ConnectionId">
/// SignalR 服务端连接标识。
/// </param>
/// <param name="Hub">
/// agent 或 visitor 端点类别。
/// </param>
/// <param name="InstanceId">
/// 持有此连接的应用实例标识。
/// </param>
/// <param name="AccountId">
/// 通过认证的访客或客服账号。
/// </param>
/// <param name="AssistantConfigId">
/// 经服务端授权的助手范围。
/// </param>
/// <param name="ConversationId">
/// 访客连接限定的会话。
/// </param>
/// <param name="Guest">
/// 是否由匿名会话凭据换票。
/// </param>
/// <param name="LastValidatedAt">
/// 最近一次外部及本地权限复核时刻。
/// </param>
/// <param name="ExpiresAt">
/// Redis 索引过期时刻。
/// </param>
/// <param name="Suspended">
/// 外部权限暂时无法复核时暂停事件投递，但保留索引供后续恢复。
/// </param>
public sealed record RealtimeConnection(string ConnectionId, string Hub, string InstanceId, string AccountId,
    string AssistantConfigId, string? ConversationId, bool Guest, DateTimeOffset LastValidatedAt, DateTimeOffset ExpiresAt, bool Suspended = false);

/// <summary>
/// 当前 Web 进程的随机运行实例标识，不作为业务主体或权限依据。
/// </summary>
/// <param name="Value">
/// 当前进程生命周期内稳定的实例标识。
/// </param>
public sealed record RealtimeInstanceIdentity(string Value);

/// <summary>
/// 跨实例查找、续租和撤销 Hub 连接授权索引。
/// </summary>
public interface IRealtimeSubscriptionRegistry
{
    /// <summary>
    /// 持久记录一次已授权 Hub 连接。
    /// </summary>
    Task AddAsync(RealtimeConnection value, CancellationToken ct);

    /// <summary>
    /// 按连接标识读取已授权范围。
    /// </summary>
    Task<RealtimeConnection?> FindAsync(string connectionId, CancellationToken ct);

    /// <summary>
    /// 仅续租仍存在的连接，避免复核与断开并发时重新建立已删除的订阅。
    /// </summary>
    Task RefreshAsync(RealtimeConnection value, CancellationToken ct);

    /// <summary>
    /// 删除连接记录及其查询索引。
    /// </summary>
    Task RemoveAsync(string connectionId, CancellationToken ct);

    /// <summary>
    /// 读取所有仍在有效期内的连接。
    /// </summary>
    Task<IReadOnlyList<RealtimeConnection>> ActiveAsync(CancellationToken ct);

    /// <summary>
    /// 读取有权限访问指定助手的客服连接。
    /// </summary>
    Task<IReadOnlyList<RealtimeConnection>> AgentsAsync(string? assistantConfigId, CancellationToken ct);

    /// <summary>
    /// 读取限定到指定会话的访客连接。
    /// </summary>
    Task<IReadOnlyList<RealtimeConnection>> VisitorsAsync(string conversationId, CancellationToken ct);

    /// <summary>
    /// 读取由当前进程持有的有效连接，用于定时复核。
    /// </summary>
    Task<IReadOnlyList<RealtimeConnection>> InstanceAsync(string instanceId, CancellationToken ct);
}

/// <summary>
/// 单实例运行时的内存连接目录，集成环境默认使用 Redis 实现。
/// </summary>
public sealed class InMemoryRealtimeSubscriptionRegistry(TimeProvider clock) : IRealtimeSubscriptionRegistry
{
    private readonly ConcurrentDictionary<string, RealtimeConnection> values = new(StringComparer.Ordinal);

    /// <summary>
    /// 保存单个实例内的已授权连接记录。
    /// </summary>
    public Task AddAsync(RealtimeConnection value, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        values[value.ConnectionId] = value;
        return Task.CompletedTask;
    }

    /// <summary>
    /// 只返回尚未过期的本地连接记录。
    /// </summary>
    public Task<RealtimeConnection?> FindAsync(string connectionId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(values.TryGetValue(connectionId, out var value) && value.ExpiresAt > clock.GetUtcNow() ? value : null);
    }

    /// <summary>
    /// 原子更新已有连接的有效期和复核状态，不重新添加已断开或撤销的连接。
    /// </summary>
    public Task RefreshAsync(RealtimeConnection value, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (values.TryGetValue(value.ConnectionId, out var current))
            values.TryUpdate(value.ConnectionId, value, current);
        return Task.CompletedTask;
    }

    /// <summary>
    /// 删除指定连接记录。
    /// </summary>
    public Task RemoveAsync(string connectionId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        values.TryRemove(connectionId, out _);
        return Task.CompletedTask;
    }

    /// <summary>
    /// 返回当前未过期的连接快照。
    /// </summary>
    public Task<IReadOnlyList<RealtimeConnection>> ActiveAsync(CancellationToken ct) => ReadAsync(null, null, ct);

    /// <summary>
    /// 按助手范围筛选客服连接。
    /// </summary>
    public Task<IReadOnlyList<RealtimeConnection>> AgentsAsync(string? assistantConfigId, CancellationToken ct) => ReadAsync("agent", assistantConfigId, ct);

    /// <summary>
    /// 按会话筛选访客连接。
    /// </summary>
    public Task<IReadOnlyList<RealtimeConnection>> VisitorsAsync(string conversationId, CancellationToken ct) =>
        ReadAsync("visitor", conversationId, ct);

    /// <summary>
    /// 只返回当前应用实例负责的连接。
    /// </summary>
    public async Task<IReadOnlyList<RealtimeConnection>> InstanceAsync(string instanceId, CancellationToken ct) =>
        (await ReadAsync(null, null, ct)).Where(x => x.InstanceId == instanceId).ToArray();

    /// <summary>
    /// 统一按有效期和可选范围筛选连接记录。
    /// </summary>
    private Task<IReadOnlyList<RealtimeConnection>> ReadAsync(string? hub, string? scope, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var now = clock.GetUtcNow();
        var result = values.Values.Where(x => x.ExpiresAt > now &&
            (hub is null || x.Hub == hub) && (scope is null || (hub == "visitor" ? x.ConversationId : x.AssistantConfigId) == scope)).ToArray();
        return Task.FromResult<IReadOnlyList<RealtimeConnection>>(result);
    }
}

/// <summary>
/// 使用 Redis Sorted Set 和有期限连接键维护跨实例订阅目录。
/// </summary>
/// <param name="redis">
/// Redis Backplane 共用的连接复用器。
/// </param>
/// <param name="clock">
/// UTC 时钟。
/// </param>
public sealed class RedisRealtimeSubscriptionRegistry(IConnectionMultiplexer redis, TimeProvider clock) : IRealtimeSubscriptionRegistry
{
    private const string ActiveIndex = "ai-customer-service:realtime:active";
    private const string ConnectionPrefix = "ai-customer-service:realtime:connection:";

    /// <summary>
    /// 原子写入新连接及其有效期索引。
    /// </summary>
    public Task AddAsync(RealtimeConnection value, CancellationToken ct) => WriteAsync(value, false, ct);

    /// <summary>
    /// 在同一 Redis 事务中写入连接与索引，续租时要求连接键仍存在。
    /// </summary>
    private async Task WriteAsync(RealtimeConnection value, bool onlyExisting, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var transaction = redis.GetDatabase().CreateTransaction();
        var key = ConnectionKey(value.ConnectionId);
        if (onlyExisting) transaction.AddCondition(Condition.KeyExists(key));
        var json = JsonSerializer.Serialize(value);
        var expiry = TimeSpan.FromSeconds(Math.Max(1, (value.ExpiresAt - clock.GetUtcNow()).TotalSeconds));
        var operations = new List<Task>
        {
            transaction.StringSetAsync(key, json, expiry),
            transaction.SortedSetAddAsync(ActiveIndex, value.ConnectionId, value.ExpiresAt.ToUnixTimeMilliseconds())
        };
        if (value.Hub == "agent") operations.Add(transaction.SortedSetAddAsync(AssistantIndex(value.AssistantConfigId), value.ConnectionId, value.ExpiresAt.ToUnixTimeMilliseconds()));
        if (value.Hub == "visitor" && value.ConversationId is not null)
            operations.Add(transaction.SortedSetAddAsync(ConversationIndex(value.ConversationId), value.ConnectionId, value.ExpiresAt.ToUnixTimeMilliseconds()));
        if (await transaction.ExecuteAsync()) await Task.WhenAll(operations);
    }

    /// <summary>
    /// 读取单个连接的 JSON 索引并丢弃过期记录。
    /// </summary>
    public async Task<RealtimeConnection?> FindAsync(string connectionId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var value = await redis.GetDatabase().StringGetAsync(ConnectionKey(connectionId));
        if (!value.HasValue) return null;
        var result = JsonSerializer.Deserialize<RealtimeConnection>(value.ToString());
        if (result?.ExpiresAt > clock.GetUtcNow()) return result;
        await RemoveAsync(connectionId, ct);
        return null;
    }

    /// <summary>
    /// 仅当连接仍存在时，原子更新授权记录及有效期索引。
    /// </summary>
    public Task RefreshAsync(RealtimeConnection value, CancellationToken ct) => WriteAsync(value, true, ct);

    /// <summary>
    /// 删除连接详情及其当前助手或会话索引。
    /// </summary>
    public async Task RemoveAsync(string connectionId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var db = redis.GetDatabase();
        var value = await FindRawAsync(db, connectionId);
        var operations = new List<Task> { db.KeyDeleteAsync(ConnectionKey(connectionId)), db.SortedSetRemoveAsync(ActiveIndex, connectionId) };
        if (value?.Hub == "agent") operations.Add(db.SortedSetRemoveAsync(AssistantIndex(value.AssistantConfigId), connectionId));
        if (value?.Hub == "visitor" && value.ConversationId is not null)
            operations.Add(db.SortedSetRemoveAsync(ConversationIndex(value.ConversationId), connectionId));
        await Task.WhenAll(operations);
    }

    /// <summary>
    /// 读取所有尚未过期的连接记录。
    /// </summary>
    public Task<IReadOnlyList<RealtimeConnection>> ActiveAsync(CancellationToken ct) => ReadIndexAsync(ActiveIndex, ct);

    /// <summary>
    /// 读取指定助手客服连接，空助手表示所有助手的客服连接。
    /// </summary>
    public Task<IReadOnlyList<RealtimeConnection>> AgentsAsync(string? assistantConfigId, CancellationToken ct) =>
        assistantConfigId is null ? ActiveHubAsync("agent", ct) : ReadIndexAsync(AssistantIndex(assistantConfigId), ct);

    /// <summary>
    /// 按会话范围读取访客连接。
    /// </summary>
    public Task<IReadOnlyList<RealtimeConnection>> VisitorsAsync(string conversationId, CancellationToken ct) => ReadIndexAsync(ConversationIndex(conversationId), ct);

    /// <summary>
    /// 过滤当前进程持有的连接以执行账号权限复核。
    /// </summary>
    public async Task<IReadOnlyList<RealtimeConnection>> InstanceAsync(string instanceId, CancellationToken ct) =>
        (await ActiveAsync(ct)).Where(x => x.InstanceId == instanceId).ToArray();

    /// <summary>
    /// 按 Hub 类别筛选连接，不向 Redis 建立不受限的模式扫描。
    /// </summary>
    private async Task<IReadOnlyList<RealtimeConnection>> ActiveHubAsync(string hub, CancellationToken ct) =>
        (await ActiveAsync(ct)).Where(x => x.Hub == hub).ToArray();

    /// <summary>
    /// 读取有序索引，清除过期成员并恢复有效连接快照。
    /// </summary>
    private async Task<IReadOnlyList<RealtimeConnection>> ReadIndexAsync(string index, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var db = redis.GetDatabase();
        var now = clock.GetUtcNow();
        var stale = await db.SortedSetRangeByScoreAsync(index, double.NegativeInfinity, now.ToUnixTimeMilliseconds());
        if (stale.Length > 0) await db.SortedSetRemoveAsync(index, stale);
        var ids = await db.SortedSetRangeByScoreAsync(index, now.ToUnixTimeMilliseconds() + 1, double.PositiveInfinity);
        if (ids.Length == 0) return [];
        var keys = ids.Select(value => (RedisKey)ConnectionKey(value.ToString())).ToArray();
        var values = await db.StringGetAsync(keys);
        var result = new List<RealtimeConnection>(ids.Length);
        var missing = new List<RedisValue>();
        for (var indexOfValue = 0; indexOfValue < values.Length; indexOfValue++)
        {
            if (!values[indexOfValue].HasValue)
            {
                missing.Add(ids[indexOfValue]);
                continue;
            }
            var item = JsonSerializer.Deserialize<RealtimeConnection>(values[indexOfValue].ToString());
            if (item is not null && item.ExpiresAt > now) result.Add(item);
            else missing.Add(ids[indexOfValue]);
        }
        if (missing.Count > 0) await db.SortedSetRemoveAsync(index, missing.ToArray());
        return result;
    }

    /// <summary>
    /// 读取单连接数据，不触发过期记录清理递归。
    /// </summary>
    private static async Task<RealtimeConnection?> FindRawAsync(IDatabase db, string connectionId)
    {
        var value = await db.StringGetAsync(ConnectionKey(connectionId));
        return value.HasValue ? JsonSerializer.Deserialize<RealtimeConnection>(value.ToString()) : null;
    }

    /// <summary>
    /// 创建应用级连接键。
    /// </summary>
    private static string ConnectionKey(string connectionId) => ConnectionPrefix + connectionId;

    /// <summary>
    /// 创建助手连接索引键。
    /// </summary>
    private static string AssistantIndex(string assistant) => "ai-customer-service:realtime:assistant:" + assistant;

    /// <summary>
    /// 创建访客会话连接索引键。
    /// </summary>
    private static string ConversationIndex(string conversation) => "ai-customer-service:realtime:conversation:" + conversation;
}
