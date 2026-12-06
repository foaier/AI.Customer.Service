using System.Globalization;
using System.Text.Json;
using AI.Customer.Service.Domain.Models;
using AI.Customer.Service.Infrastructure.Adapters;
using AI.Customer.Service.Infrastructure.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace AI.Customer.Service.Web.Realtime;

/// <summary>
/// 常驻 RabbitMQ 消费者，失败事件经延迟队列重试后进入持久死信队列。
/// </summary>
/// <param name="rabbit">
/// RabbitMQ 发布和拓扑客户端。
/// </param>
/// <param name="scopes">
/// 为每条消息创建独立权限及 SignalR 分发作用域。
/// </param>
/// <param name="options">
/// 消费队列配置。
/// </param>
/// <param name="logger">
/// 消费异常不包含事件正文。
/// </param>
public sealed class RealtimeEventConsumerWorker(RabbitMqRealtimeClient rabbit, IServiceScopeFactory scopes,
    IOptions<RealtimeBrokerOptions> options, ILogger<RealtimeEventConsumerWorker> logger) : BackgroundService
{
    /// <summary>
    /// 持续消费事件，代理断开时按退避间隔重新建立 Channel。
    /// </summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var delay = TimeSpan.FromSeconds(1);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var channel = await rabbit.CreateConsumerChannelAsync(stoppingToken);
                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += (_, delivery) => ReceiveAsync(channel, delivery, stoppingToken);
                await channel.BasicConsumeAsync(options.Value.Queue, autoAck: false, consumer, stoppingToken);
                delay = TimeSpan.FromSeconds(1);
                await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError("RabbitMQ realtime consumer disconnected Failure={Failure}", error.GetType().Name);
                await Task.Delay(delay, stoppingToken);
                delay = TimeSpan.FromSeconds(Math.Min(30, delay.TotalSeconds * 2));
            }
        }
    }

    /// <summary>
    /// 发布提示成功后确认原消息，失败时先确认重试或死信副本再确认原消息。
    /// </summary>
    private async Task ReceiveAsync(IChannel channel, BasicDeliverEventArgs delivery, CancellationToken ct)
    {
        try
        {
            var value = JsonSerializer.Deserialize<RealtimeEvent>(delivery.Body.Span)
                ?? throw new JsonException("RabbitMQ 实时事件为空");
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<RealtimeSignalRDispatcher>().DispatchAsync(value, ct);
            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: true, CancellationToken.None);
        }
        catch (Exception error)
        {
            var attempt = RetryCount(delivery.BasicProperties);
            try
            {
                await rabbit.PublishRetryAsync(delivery.Body, attempt + 1, dead: attempt >= 5, ct);
                await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, ct);
                logger.LogWarning("RabbitMQ realtime event deferred EventId={EventId} Attempt={Attempt} Failure={Failure}",
                    delivery.BasicProperties.MessageId, attempt + 1, error.GetType().Name);
            }
            catch (Exception publishError)
            {
                logger.LogError("RabbitMQ realtime retry publish failed EventId={EventId} Failure={Failure}",
                    delivery.BasicProperties.MessageId, publishError.GetType().Name);
                await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: true, CancellationToken.None);
            }
        }
    }

    /// <summary>
    /// 读取 RabbitMQ 重试次数，兼容 AMQP 整数、长整数和文本头。
    /// </summary>
    private static int RetryCount(IReadOnlyBasicProperties properties)
    {
        if (properties.Headers is null || !properties.Headers.TryGetValue("x-retry-count", out var raw)) return 0;
        return raw switch
        {
            byte value => value,
            short value => value,
            int value => value,
            long value => checked((int)value),
            string value when int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => 0
        };
    }
}
