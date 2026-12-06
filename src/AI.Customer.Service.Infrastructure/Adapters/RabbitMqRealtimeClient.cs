using System.Text.Json;
using AI.Customer.Service.Domain.Models;
using AI.Customer.Service.Domain.Ports;
using AI.Customer.Service.Infrastructure.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace AI.Customer.Service.Infrastructure.Adapters;

/// <summary>
/// 使用持久队列和 publisher confirm 传递实时 Outbox 事件。
/// </summary>
/// <param name="options">
/// RabbitMQ 连接及拓扑配置。
/// </param>
/// <param name="logger">
/// 不记录连接密钥或事件正文的运行日志。
/// </param>
public sealed class RabbitMqRealtimeClient(IOptions<RealtimeBrokerOptions> options, ILogger<RabbitMqRealtimeClient> logger)
    : IRealtimeEventPublisher, IAsyncDisposable
{
    private readonly SemaphoreSlim connectionGate = new(1, 1);
    private IConnection? connection;

    /// <summary>
    /// 创建可自动恢复的 AMQP 连接，并复用已连接的实例。
    /// </summary>
    public async Task<IConnection> GetConnectionAsync(CancellationToken ct)
    {
        if (connection is { IsOpen: true }) return connection;
        await connectionGate.WaitAsync(ct);
        try
        {
            if (connection is { IsOpen: true }) return connection;
            if (connection is not null)
            {
                await connection.DisposeAsync();
            }
            var value = options.Value;
            var factory = new ConnectionFactory
            {
                HostName = value.HostName,
                Port = value.Port,
                VirtualHost = value.VirtualHost,
                UserName = value.UserName,
                Password = value.Password,
                AutomaticRecoveryEnabled = true,
                TopologyRecoveryEnabled = true,
                RequestedHeartbeat = TimeSpan.FromSeconds(30),
                NetworkRecoveryInterval = TimeSpan.FromSeconds(5)
            };
            var createdConnection = await factory.CreateConnectionAsync("ai-customer-service-realtime", ct);
            try
            {
                if (createdConnection.ServerProperties is not { } serverProperties ||
                    !serverProperties.TryGetValue("version", out var rawVersion))
                {
                    throw new InvalidOperationException("RabbitMQ 握手未提供服务端版本，要求至少为 4.4");
                }

                var serverVersion = rawVersion switch
                {
                    string text => text,
                    byte[] bytes => System.Text.Encoding.UTF8.GetString(bytes),
                    _ => rawVersion?.ToString() ?? ""
                };
                RealtimeServerVersionPolicy.RequireMinimumVersion(
                    "RabbitMQ", serverVersion, RealtimeServerVersionPolicy.RabbitMqMinimumVersion);
            }
            catch
            {
                await createdConnection.DisposeAsync();
                throw;
            }

            connection = createdConnection;
            logger.LogInformation("RabbitMQ realtime connection established");
            return connection;
        }
        finally
        {
            connectionGate.Release();
        }
    }

    /// <summary>
    /// 声明消费者和重试拓扑，重复声明保持幂等。
    /// </summary>
    public async Task<IChannel> CreateConsumerChannelAsync(CancellationToken ct)
    {
        var value = options.Value;
        var current = await GetConnectionAsync(ct);
        var channel = await current.CreateChannelAsync(cancellationToken: ct);
        try
        {
            await channel.ExchangeDeclareAsync(value.Exchange, ExchangeType.Direct, durable: true, cancellationToken: ct);
            await channel.ExchangeDeclareAsync(value.Exchange + ".dead", ExchangeType.Direct, durable: true, cancellationToken: ct);
            var deadArgs = new Dictionary<string, object?> { ["x-queue-type"] = "quorum" };
            await channel.QueueDeclareAsync(value.DeadQueue, durable: true, exclusive: false, autoDelete: false, arguments: deadArgs, cancellationToken: ct);
            await channel.QueueBindAsync(value.DeadQueue, value.Exchange + ".dead", "dead", cancellationToken: ct);

            var retryArgs = new Dictionary<string, object?>
            {
                ["x-queue-type"] = "quorum",
                ["x-message-ttl"] = 5_000,
                ["x-dead-letter-exchange"] = value.Exchange,
                ["x-dead-letter-routing-key"] = "events"
            };
            await channel.QueueDeclareAsync(value.RetryQueue, durable: true, exclusive: false, autoDelete: false, arguments: retryArgs, cancellationToken: ct);

            var queueArgs = new Dictionary<string, object?>
            {
                ["x-queue-type"] = "quorum",
                ["x-dead-letter-exchange"] = value.Exchange + ".dead",
                ["x-dead-letter-routing-key"] = "dead"
            };
            await channel.QueueDeclareAsync(value.Queue, durable: true, exclusive: false, autoDelete: false, arguments: queueArgs, cancellationToken: ct);
            await channel.QueueBindAsync(value.Queue, value.Exchange, "events", cancellationToken: ct);
            await channel.BasicQosAsync(0, value.PrefetchCount, global: false, cancellationToken: ct);
            return channel;
        }
        catch
        {
            await channel.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// 发布持久事件并等待代理确认；未路由或被拒绝的事件保留在 Outbox 重试。
    /// </summary>
    public async Task PublishAsync(RealtimeEvent value, CancellationToken ct)
    {
        var current = await GetConnectionAsync(ct);
        await using var channel = await current.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true), ct);
        var config = options.Value;
        await channel.ExchangeDeclareAsync(config.Exchange, ExchangeType.Direct, durable: true, cancellationToken: ct);
        var properties = new BasicProperties
        {
            MessageId = value.EventId,
            ContentType = "application/json",
            Persistent = true
        };
        var body = JsonSerializer.SerializeToUtf8Bytes(value);
        await channel.BasicPublishAsync(config.Exchange, "events", mandatory: true, properties, body, ct);
    }

    /// <summary>
    /// 等待确认后将处理失败事件送入延迟重试队列或持久死信队列。
    /// </summary>
    public async Task PublishRetryAsync(ReadOnlyMemory<byte> body, int attempt, bool dead, CancellationToken ct)
    {
        var current = await GetConnectionAsync(ct);
        await using var channel = await current.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true), ct);
        var properties = new BasicProperties
        {
            ContentType = "application/json",
            Persistent = true,
            Headers = new Dictionary<string, object?> { ["x-retry-count"] = attempt }
        };
        var destination = dead ? options.Value.DeadQueue : options.Value.RetryQueue;
        await channel.BasicPublishAsync("", destination, mandatory: true, properties, body, ct);
    }

    /// <summary>
    /// 释放 RabbitMQ 连接和串行创建门闩。
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (connection is not null) await connection.DisposeAsync();
        connectionGate.Dispose();
    }
}
