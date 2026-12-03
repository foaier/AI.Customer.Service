namespace AI.Customer.Service.Domain.Models;

/// <summary>
/// 企业微信消息推送的持久开关和业务群配置。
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
    /// SALES、VISITOR、FINANCE、EMP 对应的官方企微机器人 Hook ID
    /// </summary>
    public Dictionary<string, string> ChatGroup { get; set; } = [];

    /// <summary>
    /// 业务类别到通知群类别的固定映射
    /// </summary>
    public static string GroupKey(Category category) => category switch
    {
        Category.EXHIBITOR => "SALES",
        Category.VISITOR => "VISITOR",
        Category.FINANCE => "FINANCE",
        _ => "EMP"
    };
}
