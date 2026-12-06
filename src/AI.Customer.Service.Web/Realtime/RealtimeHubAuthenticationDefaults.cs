namespace AI.Customer.Service.Web.Realtime;

/// <summary>
/// SignalR Hub 路由和专用访客票据认证常量。
/// </summary>
public static class RealtimeHubAuthenticationDefaults
{
    /// <summary>
    /// 访客短期票据认证方案名。
    /// </summary>
    public const string VisitorScheme = "VisitorHubTicket";

    /// <summary>
    /// 客服端 SignalR Hub 路径。
    /// </summary>
    public const string AgentPath = "/hubs/agent";

    /// <summary>
    /// 访客端 SignalR Hub 路径。
    /// </summary>
    public const string VisitorPath = "/hubs/visitor";
}
