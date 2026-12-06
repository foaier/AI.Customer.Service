namespace AI.Customer.Service.Web.Realtime;

/// <summary>
/// 所有 SignalR 组名由服务端根据已授权范围构造。
/// </summary>
public static class RealtimeHubGroups
{
    /// <summary>
    /// 生成指定助手客服队列的服务端组名。
    /// </summary>
    public static string AgentAssistant(string assistantConfigId) => $"agent:assistant:{assistantConfigId}";

    /// <summary>
    /// 生成指定会话访客的服务端组名。
    /// </summary>
    public static string VisitorConversation(string conversationId) => $"visitor:conversation:{conversationId}";
}
