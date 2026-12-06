namespace AI.Customer.Service.Infrastructure.Configuration;

/// <summary>
/// RabbitMQ 实时事件传输配置；未启用时不连接外部消息代理。
/// </summary>
public sealed class RealtimeBrokerOptions
{
    /// <summary>
    /// 启用 Outbox Relay 和 RabbitMQ 消费者。
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// RabbitMQ 主机名。
    /// </summary>
    public string HostName { get; set; } = "localhost";

    /// <summary>
    /// RabbitMQ AMQP 端口。
    /// </summary>
    public int Port { get; set; } = 5672;

    /// <summary>
    /// RabbitMQ 虚拟主机。
    /// </summary>
    public string VirtualHost { get; set; } = "/";

    /// <summary>
    /// RabbitMQ 服务账号。
    /// </summary>
    public string UserName { get; set; } = "guest";

    /// <summary>
    /// RabbitMQ 服务账号密钥。
    /// </summary>
    public string Password { get; set; } = "guest";

    /// <summary>
    /// 持久主题交换机。
    /// </summary>
    public string Exchange { get; set; } = "ai.customer.service.realtime";

    /// <summary>
    /// 由同一服务实例集群竞争消费的持久广播队列。
    /// </summary>
    public string Queue { get; set; } = "ai.customer.service.realtime.broadcast";

    /// <summary>
    /// 事件处理失败后的延迟重试队列。
    /// </summary>
    public string RetryQueue { get; set; } = "ai.customer.service.realtime.retry";

    /// <summary>
    /// 超过重试上限后的持久死信队列。
    /// </summary>
    public string DeadQueue { get; set; } = "ai.customer.service.realtime.dead";

    /// <summary>
    /// 单个消费者最多预取的未确认事件数。
    /// </summary>
    public ushort PrefetchCount { get; set; } = 32;
}
