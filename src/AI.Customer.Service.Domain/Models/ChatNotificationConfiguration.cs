namespace AI.Customer.Service.Domain.Models;

/// <summary>
/// 企业微信消息推送的持久开关和动态客服组接收人配置。
/// </summary>
public sealed class ChatNotificationConfiguration : Aggregate
{
    /// <summary>
    /// 控制即时群通知、旧提醒和邮件投递；默认关闭，且必须同时启用部署总开关。
    /// </summary>
    public bool Enabled { get; set; }
    /// <summary>
    /// 客服站点 HTTPS 根地址，通知链接不携带凭据
    /// </summary>
    public string PublicBaseUrl { get; set; } = "";
    /// <summary>
    /// 动态客服组标识对应的机器人凭据及独立接收方版本，清除接收人时保留版本标记。
    /// </summary>
    public Dictionary<string, NotificationGroupHook> GroupHooks { get; set; } = [];
}

/// <summary>
/// 单个动态客服组的机器人凭据及独立版本。
/// </summary>
/// <param name="HookId">
/// 企业微信群机器人的 Hook ID。
/// </param>
/// <param name="Version">
/// Hook 接收方配置版本，阻止旧通知在重试时误投新目标。
/// </param>
public sealed record NotificationGroupHook(string? HookId, long Version);
