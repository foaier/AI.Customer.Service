namespace AI.Customer.Service.Infrastructure.Configuration;

/// <summary>
/// 校验实时消息基础设施的服务端最低版本。
/// </summary>
public static class RealtimeServerVersionPolicy
{
    /// <summary>
    /// RabbitMQ 实时事件传输要求的最低服务端版本。
    /// </summary>
    public static Version RabbitMqMinimumVersion { get; } = new(4, 4);

    /// <summary>
    /// SignalR Redis Backplane 要求的最低服务端版本。
    /// </summary>
    public static Version RedisMinimumVersion { get; } = new(8, 10);

    /// <summary>
    /// 解析服务端版本并在低于最低要求或版本格式无效时拒绝连接。
    /// </summary>
    /// <param name="serviceName">
    /// 用于错误信息的服务名称。
    /// </param>
    /// <param name="actualVersion">
    /// 代理握手或服务器信息返回的版本文本。
    /// </param>
    /// <param name="minimumVersion">
    /// 该服务允许连接的最低版本。
    /// </param>
    /// <returns>
    /// 已解析的服务端版本。
    /// </returns>
    public static Version RequireMinimumVersion(string serviceName, string actualVersion, Version minimumVersion)
    {
        if (!Version.TryParse(actualVersion, out var parsedVersion))
        {
            throw new InvalidOperationException($"无法识别 {serviceName} 服务端版本 '{actualVersion}'，要求至少为 {minimumVersion}");
        }

        if (parsedVersion < minimumVersion)
        {
            throw new InvalidOperationException($"{serviceName} 服务端版本 {parsedVersion} 低于最低要求 {minimumVersion}");
        }

        return parsedVersion;
    }
}
