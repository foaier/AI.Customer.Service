namespace AI.Customer.Service.Web.Realtime;

/// <summary>
/// Redis 连接配置；启用时同时提供 SignalR Backplane 和跨实例连接目录。
/// </summary>
public sealed class RealtimeRedisOptions
{
    /// <summary>
    /// 是否启用 Redis Backplane 和分布式订阅目录。
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Redis 8.10 连接串，包含 TLS、认证和数据库编号等部署参数。
    /// </summary>
    public string ConnectionString { get; set; } = "";

    /// <summary>
    /// SignalR Backplane 的 Redis 通道前缀，避免与其他应用串流。
    /// </summary>
    public string ChannelPrefix { get; set; } = "AI.Customer.Service";
}

/// <summary>
/// 访客短期 SignalR 凭据签发规则。
/// </summary>
public sealed class VisitorRealtimeTicketOptions
{
    /// <summary>
    /// 独立于 OIDC 的服务端 HMAC 密钥，至少 32 字节。
    /// </summary>
    public string SigningKey { get; set; } = "";

    /// <summary>
    /// 短期 Hub 凭据的签发者。
    /// </summary>
    public string Issuer { get; set; } = "AI.Customer.Service";

    /// <summary>
    /// 短期 Hub 凭据的专用受众。
    /// </summary>
    public string Audience { get; set; } = "AI.Customer.Service.VisitorHub";

    /// <summary>
    /// 访客 Hub 凭据有效秒数，固定由服务端控制。
    /// </summary>
    public int LifetimeSeconds { get; set; } = 120;
}
