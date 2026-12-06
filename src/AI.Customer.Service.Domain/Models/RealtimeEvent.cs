namespace AI.Customer.Service.Domain.Models;

/// <summary>
/// 通过可靠消息代理传递的最小实时刷新事件。
/// </summary>
/// <param name="EventId">
/// Outbox 事件稳定标识。
/// </param>
/// <param name="EventType">
/// 刷新事件类型。
/// </param>
/// <param name="ConversationId">
/// 可空的目标会话。
/// </param>
/// <param name="AssistantConfigId">
/// 可空的可信助手范围。
/// </param>
/// <param name="OccurredAt">
/// 业务事务提交时刻。
/// </param>
public sealed record RealtimeEvent(string EventId, string EventType, string? ConversationId, string? AssistantConfigId, DateTime OccurredAt);
