using AI.Customer.Service.Infrastructure.Configuration;
using StackExchange.Redis;

namespace AI.Customer.Service.Web.Realtime;

/// <summary>
/// 确认启用的 Redis 实例符合 SignalR Backplane 的最低版本要求。
/// </summary>
internal static class RealtimeRedisVersionValidator
{
    /// <summary>
    /// 校验当前已连接的 Redis 节点，避免低版本节点进入实时服务拓扑。
    /// </summary>
    /// <param name="connection">
    /// 已建立连接的 Redis 多路复用器。
    /// </param>
    internal static void Validate(IConnectionMultiplexer connection)
    {
        var connectedServers = connection.GetEndPoints()
            .Select(endpoint => connection.GetServer(endpoint))
            .Where(server => server.IsConnected)
            .ToArray();
        if (connectedServers.Length == 0)
        {
            throw new InvalidOperationException("Redis 没有可校验的已连接节点，要求至少为 8.10");
        }

        foreach (var server in connectedServers)
        {
            var versionLine = (server.InfoRaw("server") ?? "")
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.TrimEnd('\r'))
                .FirstOrDefault(line => line.StartsWith("redis_version:", StringComparison.Ordinal));
            var serverVersion = versionLine?[("redis_version:").Length..] ?? "";
            RealtimeServerVersionPolicy.RequireMinimumVersion(
                "Redis", serverVersion, RealtimeServerVersionPolicy.RedisMinimumVersion);
        }
    }
}
