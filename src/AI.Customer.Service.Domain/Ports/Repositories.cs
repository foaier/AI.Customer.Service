using AI.Customer.Service.Domain.Models;

namespace AI.Customer.Service.Domain.Ports;

/// <summary>
/// 同数据源短事务端口，归属写锁、聚合、回执和待投递事件必须原子提交。
/// </summary>
public interface IUnitOfWork
{
    /// <summary>
    /// 在数据库串行化事务内执行本地业务，不允许远程调用。
    /// </summary>
    Task<T> ExecuteAsync<T>(Func<Task<T>> action, CancellationToken ct);
}

/// <summary>
/// 可靠实时事件的唯一持久化访问端口。
/// </summary>
public interface IRealtimeOutboxRepository
{
    /// <summary>
    /// 按到期顺序读取有界的待发布事件。
    /// </summary>
    Task<List<RealtimeOutbox>> DueAsync(DateTime now, int limit, CancellationToken ct);

    /// <summary>
    /// 在当前事务内读取并跟踪指定事件。
    /// </summary>
    Task<RealtimeOutbox?> FindAsync(string id, CancellationToken ct);

    /// <summary>
    /// 把事件加入当前业务或 Relay 事务。
    /// </summary>
    void Add(RealtimeOutbox value);
}

/// <summary>
/// Conversation owner 的唯一会话、轮次及消息写入端口。
/// </summary>
public interface IConversationRepository
{
    /// <summary>
    /// 恢复成功轮次的调查资格评估，已检查轮次不重复扫描。
    /// </summary>
    Task<List<Conversation>> SurveyCandidatesAsync(int limit, CancellationToken ct);
    /// <summary>
    /// 按会话标识查找记录，后续必须校验助手范围及访问主体。
    /// </summary>
    Task<Conversation?> FindAsync(string id, CancellationToken ct);
    /// <summary>
    /// 新增共享 AI/人工会话。
    /// </summary>
    void Add(Conversation conversation);
    /// <summary>
    /// 登记真实 AI 轮次。
    /// </summary>
    void AddTurn(AiTurn turn);
    /// <summary>
    /// 按完整范围查找轮次。
    /// </summary>
    Task<AiTurn?> TurnAsync(Scope scope, string turn, CancellationToken ct);
    /// <summary>
    /// 读取最多指定数量的真实 AI 历史。
    /// </summary>
    Task<List<AiTurn>> TurnsAsync(Scope scope, int limit, CancellationToken ct);
    /// <summary>
    /// 保存单一时间线的人工消息。
    /// </summary>
    void AddMessage(HumanMessage message);
    /// <summary>
    /// 同主体稳定消息键查询，用于内容幂等。
    /// </summary>
    Task<HumanMessage?> MessageByKeyAsync(Scope scope, string actor, string key, CancellationToken ct);
    /// <summary>
    /// 按持久序列分页恢复人工消息。
    /// </summary>
    Task<List<HumanMessage>> MessagesAsync(Scope scope, long afterSeq, int limit, CancellationToken ct);
    /// <summary>
    /// 按固定接待周期分页读取人工消息，不推进任何回执水位。
    /// </summary>
    Task<List<HumanMessage>> EpisodeMessagesAsync(Scope scope, string episode, long afterSeq, int limit, CancellationToken ct);
    /// <summary>
    /// 读取当前主体的回执水位。
    /// </summary>
    Task<MessageReceipt?> ReceiptAsync(Scope scope, string actor, CancellationToken ct);
    /// <summary>
    /// 当前客服所有本人接待周期的访客消息未读摘要。
    /// </summary>
    Task<List<InboxMessageStats>> InboxMessageStatsAsync(string? assistant, IReadOnlyCollection<string> groups, string actor, CancellationToken ct);
    /// <summary>
    /// 首次建立主体回执。
    /// </summary>
    void AddReceipt(MessageReceipt receipt);
    /// <summary>
    /// 分页导出指定助手的会话，不暴露其它组织。
    /// </summary>
    Task<List<Conversation>> PageAsync(string assistant, int page, int size, CancellationToken ct);
}

/// <summary>
/// 客服 owner 的接待、等待、建议和命令回执端口。
/// </summary>
public interface IReceptionRepository
{
    /// <summary>
    /// 检查指定组内客服是否仍认领着未结束接待。
    /// </summary>
    Task<bool> HasActiveReceptionAsync(string groupId, string accountId, CancellationToken ct);
    /// <summary>
    /// 读取完整范围内最新周期，无记录保持空。
    /// </summary>
    Task<Episode?> LatestAsync(Scope scope, CancellationToken ct);
    /// <summary>
    /// 固定原周期，不随后续申请变化。
    /// </summary>
    Task<Episode?> EpisodeAsync(Scope scope, string episode, CancellationToken ct);
    /// <summary>
    /// 创建接待周期。
    /// </summary>
    void Add(Episode episode);
    /// <summary>
    /// 按助手和当前权限组过滤队列。
    /// </summary>
    Task<List<Episode>> QueueAsync(string assistant, IReadOnlyCollection<string> groups, string actor, CancellationToken ct);
    /// <summary>
    /// 完整授权范围的收件箱接待投影，不分页。
    /// </summary>
    Task<List<Episode>> InboxEpisodesAsync(string? assistant, IReadOnlyCollection<string> groups, string actor, CancellationToken ct);
    /// <summary>
    /// 分页读取当前成员本人已完成的接待周期。
    /// </summary>
    Task<List<Episode>> CompletedAsync(string assistant, IReadOnlyCollection<string> groups, string actor, int skip, int take,
        string? email, DateTime? closedFrom, DateTime? closedBefore, CancellationToken ct);
    /// <summary>
    /// 恢复到期的在线接待自动结单候选。
    /// </summary>
    Task<List<Episode>> AutoCloseCandidatesAsync(DateTime now, int limit, CancellationToken ct);
    /// <summary>
    /// 统计同组织所有助手的当前接待容量。
    /// </summary>
    Task<int> ActiveCountAsync(string actor, CancellationToken ct);
    /// <summary>
    /// 读取原周期等待事实。
    /// </summary>
    Task<Waiting?> WaitingAsync(Scope scope, string episode, CancellationToken ct);
    /// <summary>
    /// 批量读取已授权接待周期的联系邮箱和称呼，不读取留言正文。
    /// </summary>
    Task<Dictionary<string, EpisodeContact>> ContactsAsync(IReadOnlyCollection<string> episodes, CancellationToken ct);
    /// <summary>
    /// 首次建立等待窗口。
    /// </summary>
    void AddWaiting(Waiting waiting);
    /// <summary>
    /// 保存受限工具建议卡。
    /// </summary>
    void AddProposal(Proposal proposal);
    /// <summary>
    /// 读取固定建议卡。
    /// </summary>
    Task<Proposal?> ProposalAsync(Scope scope, string id, CancellationToken ct);
    /// <summary>
    /// 恢复有效建议卡。
    /// </summary>
    Task<List<Proposal>> PendingAsync(Scope scope, DateTime now, CancellationToken ct);
    /// <summary>
    /// 读取首次命令回执，同键仍需比较摘要。
    /// </summary>
    Task<CommandReceipt?> CommandAsync(Scope scope, string actor, string action, string key, CancellationToken ct);
    /// <summary>
    /// 不可变地登记成功命令回执。
    /// </summary>
    void AddCommand(CommandReceipt receipt);
}

/// <summary>
/// 本地路由和营业日历 owner，账号资料只由外部端口核验。
/// </summary>
public interface IConfigurationRepository
{
    /// <summary>
    /// 读取组织群通知配置，未初始化时为空。
    /// </summary>
    Task<ChatNotificationConfiguration?> ChatNotificationAsync(CancellationToken ct);
    /// <summary>
    /// 首次保存组织群通知配置。
    /// </summary>
    void AddChatNotification(ChatNotificationConfiguration configuration);
    /// <summary>
    /// 读取组织整体路由配置。
    /// </summary>
    Task<RoutingConfiguration?> RoutingAsync(CancellationToken ct);
    /// <summary>
    /// 首次保存本地业务组配置。
    /// </summary>
    void AddRouting(RoutingConfiguration configuration);
    /// <summary>
    /// 读取组织日历，空时由应用使用部署默认。
    /// </summary>
    Task<CalendarPolicy?> CalendarAsync(CancellationToken ct);
    /// <summary>
    /// 首次保存组织营业日历。
    /// </summary>
    void AddCalendar(CalendarPolicy calendar);
    /// <summary>
    /// 读取组织级账号在线行。
    /// </summary>
    Task<Availability?> AvailabilityAsync(string account, CancellationToken ct);
    /// <summary>
    /// 首次建立默认离线运行行，不自动上线。
    /// </summary>
    void AddAvailability(Availability availability);
}

/// <summary>
/// 原跟进工单的表单、认领和最终回复端口。
/// </summary>
public interface IFollowupRepository
{
    /// <summary>
    /// 固定原周期查询留言。
    /// </summary>
    Task<Followup?> FindAsync(Scope scope, string episode, CancellationToken ct);
    /// <summary>
    /// 保存访客明确提交的留言。
    /// </summary>
    void Add(Followup form);
    /// <summary>
    /// 查询原周期最终回复。
    /// </summary>
    Task<FollowupResponse?> ResponseAsync(Scope scope, string episode, CancellationToken ct);
    /// <summary>
    /// 保存最终回复正文，不能在发送前显示已处理。
    /// </summary>
    void AddResponse(FollowupResponse response);
    /// <summary>
    /// 先过滤当前客服可见且未结案的工单，再按提交顺序分页。
    /// </summary>
    Task<List<Followup>> QueueAsync(string assistant, IReadOnlyCollection<string> groups, string actor, int skip, int take, CancellationToken ct);
    /// <summary>
    /// 检查指定组成员是否仍认领未结案的邮件工单，供移除成员的事务复核使用。
    /// </summary>
    Task<bool> HasAssignedWorkAsync(string group, string actor, CancellationToken ct);
    /// <summary>
    /// 在数据库中过滤当前客服可见且未结案的表单，返回不含正文和联系方式的提醒摘要。
    /// </summary>
    Task<List<FollowupInboxItem>> InboxAsync(string? assistant, IReadOnlyCollection<string> groups, string actor, CancellationToken ct);
    /// <summary>
    /// 批量读取本客服已查看的留言周期。
    /// </summary>
    Task<HashSet<string>> SeenEpisodeIdsAsync(IReadOnlyCollection<string> episodes, string actor, CancellationToken ct);
    /// <summary>
    /// 按原周期和客服读取首次查看事实。
    /// </summary>
    Task<FollowupReceipt?> ReceiptAsync(Scope scope, string episode, string actor, CancellationToken ct);
    /// <summary>
    /// 首次保存留言查看事实。
    /// </summary>
    void AddReceipt(FollowupReceipt receipt);
}

/// <summary>
/// 接待列表展示的联系方式，不包含访客留言正文。
/// </summary>
public sealed record EpisodeContact(string? Email, string? Name);

/// <summary>
/// 未结案表单的提醒摘要及当前客服的查看状态。
/// </summary>
public sealed record FollowupInboxItem(string EpisodeId, string TicketId, string State, string? AssignedTo, DateTime SubmittedAt, bool HasUnseen);

/// <summary>
/// 不含消息正文的收件箱访客消息统计。
/// </summary>
public sealed record InboxMessageStats(string EpisodeId, int UnreadCount, long LastVisitorSeq, long ReadSeq, DateTime? LastVisitorMessageAt);

/// <summary>
/// Conversation owner 的唯一满意度事实端口。
/// </summary>
public interface ISurveyRepository
{
    /// <summary>
    /// 记录模型候选或确定性用户结束证据，固定真实轮次和当前代次。
    /// </summary>
    void AddEvidence(ResolutionEvidence evidence);
    /// <summary>
    /// 恢复同轮同类证据用于同参数幂等。
    /// </summary>
    Task<ResolutionEvidence?> EvidenceAsync(Scope scope, string turn, string kind, CancellationToken ct);
    /// <summary>
    /// 一会话最多一份调查，查询不创建。
    /// </summary>
    Task<Survey?> FindAsync(Scope scope, CancellationToken ct);
    /// <summary>
    /// 保存经过真实结束证据门禁的调查。
    /// </summary>
    void Add(Survey survey);
}

/// <summary>
/// 事务内登记和事务外投递之间的可靠任务存储端口。
/// </summary>
public interface ITaskRepository
{
    /// <summary>
    /// 按稳定业务键查找任务。
    /// </summary>
    Task<ReliableTask?> FindAsync(string eventKey, CancellationToken ct);
    /// <summary>
    /// 业务事务内保存待投递事实。
    /// </summary>
    void Add(ReliableTask task);
    /// <summary>
    /// 在领取前过滤已启用通道，未启用通道不消耗尝试。
    /// </summary>
    Task<List<ReliableTask>> DueAsync(IReadOnlyCollection<string> kinds, DateTime now, int limit, CancellationToken ct, bool includePersistedNotifications = false);
    /// <summary>
    /// 按原接待组读取最近一百条通知，用于查看投递结果和定位人工恢复任务。
    /// </summary>
    Task<List<ReliableTask>> GroupNotificationsAsync(string group, CancellationToken ct);
    /// <summary>
    /// 按助手及可选会话过滤系统转人工死信，最多返回最近一千条供客服查询或恢复。
    /// </summary>
    Task<List<ReliableTask>> FailedSystemHandoffsAsync(string assistant, string? conversation, CancellationToken ct);
}
