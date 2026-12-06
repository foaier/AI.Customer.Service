namespace AI.Customer.Service.Domain.Models;

/// <summary>
/// 与业务事务共同提交的实时变化通知，数据库仍是会话和消息的事实来源。
/// </summary>
public sealed class RealtimeOutbox : Aggregate
{
    /// <summary>
    /// 变化类别，只包含可公开路由的业务类型，不保存消息正文。
    /// </summary>
    public string EventType { get; set; } = "";

    /// <summary>
    /// 受影响的会话；全局队列变化为空。
    /// </summary>
    public string? ConversationId { get; set; }

    /// <summary>
    /// 服务端助手范围；全局变化为空。
    /// </summary>
    public string? AssistantConfigId { get; set; }

    /// <summary>
    /// 事件首次随业务事务提交的本地时间。
    /// </summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>
    /// 本次可靠发布允许开始的本地时间。
    /// </summary>
    public DateTime DueAt { get; set; }

    /// <summary>
    /// 当前发布租约标识，避免并发 Relay 重复领取同一行。
    /// </summary>
    public string? LeaseId { get; set; }

    /// <summary>
    /// 当前发布租约的失效时间。
    /// </summary>
    public DateTime? LeaseUntil { get; set; }

    /// <summary>
    /// 已领取并尝试发布的次数。
    /// </summary>
    public int Attempts { get; set; }

    /// <summary>
    /// RabbitMQ publisher confirm 成功时间；未发布时为空。
    /// </summary>
    public DateTime? PublishedAt { get; set; }

    /// <summary>
    /// 最近一次发布错误类型，不保存异常正文或凭据。
    /// </summary>
    public string? LastFailure { get; set; }
}
