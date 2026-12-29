using AI.Customer.Service.Domain.Models;

namespace AI.Customer.Service.Domain.Ports;

/// <summary>
/// 用户中心只读防腐端口，本地业务组不能替代外部账号组织启用关系。
/// </summary>
public interface IAccountDirectory
{
    /// <summary>
    /// 通过用户中心核验账号并取得权威展示名称。
    /// </summary>
    Task<Member> RequireAsync(string account, CancellationToken ct);
    /// <summary>
    /// 分页读取用户中心既有人员组。
    /// </summary>
    Task<DirectoryPage<DirectoryGroup>> GroupsAsync(string? keyword, string? cursor, int limit, CancellationToken ct);
    /// <summary>
    /// 先核验组归属，再分页读取最小账号候选。
    /// </summary>
    Task<DirectoryPage<Member>> AccountsAsync(string group, string? keyword, string? cursor, int limit, CancellationToken ct);
}

/// <summary>
/// 可信助手注册端口，助手定义只能来自服务端配置。
/// </summary>
public interface IAssistantRegistry
{
    /// <summary>
    /// 读取服务端注册的可信助手，未知助手拒绝。
    /// </summary>
    AssistantDefinition Require(string assistant);
    /// <summary>
    /// 列举服务端注册的可选助手。
    /// </summary>
    IReadOnlyList<AssistantDefinition> List();
    /// <summary>
    /// 匿名创建只允许部署明确公开且全局引用唯一的助手。
    /// </summary>
    AssistantDefinition RequirePublic(string assistant);
}

/// <summary>
/// 部署配置或助手服务维护的运行定义，不包含模型密钥。
/// </summary>
/// <param name="Id">
/// 助手配置引用。
/// </param>
/// <param name="Name">
/// 助手展示名。
/// </param>
/// <param name="Language">
/// 默认语言。
/// </param>
/// <param name="AllowAnonymous">
/// 是否明确开放匿名咨询，默认 false。
/// </param>
/// <param name="ExternalIdentityRequired">
/// 新会话是否必须先绑定第三方身份再聊天，默认 false。
/// </param>
public sealed record AssistantDefinition(string Id, string Name = "智能客服", string Language = "zh-CN",
    bool AllowAnonymous = false, bool ExternalIdentityRequired = false);

/// <summary>
/// 模型协议隔离端口，业务状态只能由应用服务推进。
/// </summary>
public interface IChatModel
{
    /// <summary>
    /// 生成文本增量及受限工具结果，显式传播完整范围和轮次
    /// </summary>
    IAsyncEnumerable<ModelDelta> StreamAsync(ModelRequest request, CancellationToken ct);

    /// <summary>
    /// 按当前有效客服组识别目标组，返回值仍由业务层复核
    /// </summary>
    Task<Classification> ClassifyAsync(Scope scope, string context, IReadOnlyList<ReceptionGroup> groups, CancellationToken ct);
}

/// <summary>
/// 模型输入，可信范围单独绑定，模型不得覆盖。
/// </summary>
/// <param name="Scope">
/// 完整可信范围。
/// </param>
/// <param name="TurnId">
/// 服务端 AI 轮次。
/// </param>
/// <param name="TraceId">
/// 跨调用追踪标识。
/// </param>
/// <param name="History">
/// 最小成功历史。
/// </param>
/// <param name="UserInput">
/// 当前原始用户输入。
/// </param>
public sealed record ModelRequest(Scope Scope, string TurnId, string TraceId, IReadOnlyList<AiTurn> History, string UserInput);

/// <summary>
/// 模型的文本或受限工具候选，工具字段仍需服务端验证。
/// </summary>
/// <param name="Text">
/// 可展示文本增量。
/// </param>
/// <param name="ToolName">
/// 白名单工具名。
/// </param>
/// <param name="Arguments">
/// 工具 JSON 参数，不含可信身份。
/// </param>
public sealed record ModelDelta(string? Text, string? ToolName = null, string? Arguments = null);

/// <summary>
/// 外部通知协议端口，受理不等于最终送达。
/// </summary>
public interface INotificationPort
{
    /// <summary>
    /// 部署级消息推送总开关；未启用时不登记即时群通知、不领取外发任务，也不访问外部网关。
    /// </summary>
    bool Enabled => false;

    /// <summary>
    /// 返回真实可发送的任务类型，关闭时 Worker 不查相应任务。
    /// </summary>
    IReadOnlyCollection<string> SupportedKinds { get; }
    /// <summary>
    /// 启用基于持久通知配置的任务领取筛选；未启用配置的组织不消耗尝试。
    /// </summary>
    bool UsePersistedNotificationConfiguration => false;
    /// <summary>
    /// 按稳定 eventKey 投递并验证网关明确受理，在业务事务外执行。
    /// </summary>
    Task SendAsync(ReliableTask task, CancellationToken ct);

    /// <summary>
    /// 向指定动态客服组发送管理员触发的测试消息。
    /// </summary>
    Task SendTestGroupAsync(string groupId, CancellationToken ct) =>
        throw new NotSupportedException("通知适配器未实现分组测试推送");
}

/// <summary>
/// 可靠发布只含路由元数据的 SignalR 刷新事件。
/// </summary>
public interface IRealtimeEventPublisher
{
    /// <summary>
    /// 等待 RabbitMQ publisher confirm 后才确认发布完成。
    /// </summary>
    Task PublishAsync(RealtimeEvent value, CancellationToken ct);
}
