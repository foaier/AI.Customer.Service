using System.Text.RegularExpressions;
using System.Text.Json;
using AI.Customer.Service.Api.Contracts;
using AI.Customer.Service.Common;
using AI.Customer.Service.Domain.Models;
using AI.Customer.Service.Domain.Policies;
using AI.Customer.Service.Domain.Ports;

namespace AI.Customer.Service.Service;

/// <summary>
/// 在共享事务内按版本保存网站推送开关及动态客服组机器人凭据。
/// </summary>
/// <param name="repository">
/// 读取客服组与群通知配置的 owner。
/// </param>
/// <param name="tasks">
/// 读取和恢复动态组通知任务的 owner。
/// </param>
/// <param name="transactions">
/// 群通知配置共享事务。
/// </param>
/// <param name="notification">
/// 负责实际群消息投递及测试推送。
/// </param>
/// <param name="clock">
/// 人工重试的本地时钟。
/// </param>
public sealed class ChatNotificationService(IConfigurationRepository repository, ITaskRepository tasks,
    IUnitOfWork transactions, INotificationPort notification, TimeProvider clock)
{
    /// <summary>
    /// 读取不存在的配置仅返回禁用草稿，不初始化持久行。
    /// </summary>
    public async Task<ChatNotificationConfiguration> GetAsync(Actor actor, CancellationToken ct) =>
        await repository.ChatNotificationAsync(ct) ?? new() { Id = "chat", Version = 0 };

    /// <summary>
    /// 按客服组稳定标识更新接收人，未提交的总开关及站点沿用原值。
    /// </summary>
    public Task<ChatNotificationConfiguration> SaveAsync(Actor actor, ChatNotificationCommand command, CancellationToken ct) =>
        transactions.ExecuteAsync(async () =>
        {
            var saved = await repository.ChatNotificationAsync(ct);
            if (command.Version < 0 || (saved?.Version ?? 0) != command.Version)
                throw BusinessException.Conflict("群通知配置版本已变化，请重新加载");
            var routing = await repository.RoutingAsync(ct) ?? ConfigurationService.Defaults();
            if (command.GroupHooks is null || command.GroupHooks.Count > routing.Groups.Count ||
                command.ClearGroupIds?.Count > routing.Groups.Count)
                throw BusinessException.Invalid("动态组通知配置无效");

            var value = new ChatNotificationConfiguration
            {
                Id = "chat",
                Version = command.Version + 1,
                Enabled = command.Enabled ?? saved?.Enabled ?? false,
                PublicBaseUrl = (command.PublicBaseUrl ?? saved?.PublicBaseUrl ?? "").Trim().TrimEnd('/'),
                GroupHooks = saved?.GroupHooks.ToDictionary(pair => pair.Key, pair => pair.Value) ?? []
            };
            foreach (var id in command.ClearGroupIds ?? [])
            {
                if (!routing.Groups.Any(group => group.Id == id)) throw BusinessException.Invalid("客服组不存在");
                var old = value.GroupHooks.GetValueOrDefault(id);
                value.GroupHooks[id] = new(null, (old?.Version ?? 0) + 1);
            }
            foreach (var (groupId, raw) in command.GroupHooks)
            {
                if (!routing.Groups.Any(group => group.Id == groupId)) throw BusinessException.Invalid("客服组不存在");
                var hook = raw?.Trim() ?? "";
                if (hook.Length == 0)
                {
                    var old = value.GroupHooks.GetValueOrDefault(groupId);
                    if (old?.HookId is not null) value.GroupHooks[groupId] = new(null, old.Version + 1);
                    continue;
                }
                if (!Regex.IsMatch(hook, "\\A[A-Za-z0-9_-]{10,200}\\z")) throw BusinessException.Invalid("群机器人 Hook ID 无效");
                var previousHook = value.GroupHooks.GetValueOrDefault(groupId);
                var version = previousHook is null ? 1 : previousHook.HookId == hook ? previousHook.Version : previousHook.Version + 1;
                value.GroupHooks[groupId] = new(hook, version);
            }
            foreach (var groupId in value.GroupHooks.Keys.Where(id => routing.Groups.All(group => group.Id != id)).ToArray())
            {
                value.GroupHooks.Remove(groupId);
            }
            if (value.PublicBaseUrl.Length > 0) ValidatePublicUrl(value.PublicBaseUrl);
            if (value.Enabled) ValidatePublicUrl(value.PublicBaseUrl);

            if (saved is null)
            {
                repository.AddChatNotification(value);
                return value;
            }
            saved.Enabled = value.Enabled;
            saved.PublicBaseUrl = value.PublicBaseUrl;
            saved.GroupHooks = value.GroupHooks;
            saved.Version = value.Version;
            return saved;
        }, ct);

    /// <summary>
    /// 验证客服站点链接仅包含 HTTPS 根地址。
    /// </summary>
    public static void ValidatePublicUrl(string value)
    {
        if (value.Length > 256 || !Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            string.IsNullOrEmpty(uri.Host) || uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0)
            throw BusinessException.Invalid("请填写有效 HTTPS 客服站点地址，不含账号、查询参数或片段");
    }

    /// <summary>
    /// 通过服务端适配器向已配置客服组发送不含访客资料的测试消息。
    /// </summary>
    public async Task TestGroupAsync(Actor actor, string groupId, CancellationToken ct)
    {
        var routing = await repository.RoutingAsync(ct);
        if (routing?.Groups.All(group => group.Id != groupId) != false) throw BusinessException.Forbidden();
        await notification.SendTestGroupAsync(groupId, ct);
    }

    /// <summary>
    /// 返回动态客服组通知的安全投递状态，不返回通知正文、Hook 或邮箱。
    /// </summary>
    public async Task<object> DeliveriesAsync(Actor actor, string groupId, CancellationToken ct)
    {
        var items = await tasks.ListAsync("HANDOFF_NOTIFY", ct);
        var deliveries = items.Select(task => (Task: task, Snapshot: ReadSnapshot(task.Payload)))
            .Where(item => item.Snapshot?.GroupId == groupId)
            .OrderByDescending(item => item.Task.CreatedAt)
            .Take(100)
            .Select(item => new
            {
                item.Task.EventKey,
                item.Snapshot!.GroupId,
                item.Snapshot.GroupName,
                state = item.Task.State.ToString(),
                item.Task.Attempts,
                item.Task.LastError,
                item.Task.CreatedAt,
                item.Task.ManualRetryCount
            }).ToArray();
        return new { deliveries };
    }

    /// <summary>
    /// 管理员确认当前组接收方后，恢复该组死信并将任务绑定到当前 Hook 版本。
    /// </summary>
    public Task<object> RetryAsync(Actor actor, NotificationRetryCommand command, CancellationToken ct) =>
        transactions.ExecuteAsync<object>(async () =>
        {
            var task = await tasks.FindAsync(Guard.Text(command.EventKey, "通知任务", 512), ct)
                ?? throw BusinessException.Forbidden();
            if (task.Kind != "HANDOFF_NOTIFY" || task.State != DeliveryState.DEAD)
                throw BusinessException.Conflict("只有最终失败的客服组通知可以重试");
            var snapshot = ReadSnapshot(task.Payload);
            if (snapshot is null || snapshot.GroupId != command.GroupId)
                throw BusinessException.Forbidden();
            var routing = await repository.RoutingAsync(ct);
            if (routing?.Groups.All(group => group.Id != command.GroupId || !group.Enabled) != false)
                throw BusinessException.Conflict("客服组已停用或不存在，不能重试通知");
            var settings = await repository.ChatNotificationAsync(ct);
            var hook = settings?.GroupHooks.GetValueOrDefault(command.GroupId);
            if (hook?.HookId is null) throw BusinessException.Conflict("请先为该客服组配置群机器人");
            task.Payload = JsonSerializer.Serialize(snapshot with { GroupHookVersion = hook.Version }, JsonDefaults.Options);
            DeliveryRules.Retry(task, actor, clock.GetLocalNow().LocalDateTime);
            return new { task.EventKey, state = task.State.ToString(), task.Version, task.ManualRetryCount };
        }, ct);

    /// <summary>
    /// 返回动态组 Hook ID 掩码及部署开关状态，不泄露完整机器人凭据。
    /// </summary>
    public object View(ChatNotificationConfiguration value, IReadOnlyList<ReceptionGroup> groups) => new
    {
        value.Version,
        value.Enabled,
        deploymentEnabled = notification.Enabled,
        value.PublicBaseUrl,
        groups = groups.Select(group =>
        {
            var hook = value.GroupHooks.GetValueOrDefault(group.Id);
            return new
            {
                group.Id,
                group.Name,
                group.Enabled,
                hookConfigured = hook?.HookId is not null,
                maskedHook = hook?.HookId is { } id ? "••••" + id[^4..] : null,
                hookVersion = hook?.Version ?? 0
            };
        })
    };

    /// <summary>
    /// 解析可靠任务中的动态组快照，拒绝损坏载荷作为可展示任务。
    /// </summary>
    private static HandoffNotificationSnapshot? ReadSnapshot(string payload)
    {
        try { return JsonSerializer.Deserialize<HandoffNotificationSnapshot>(payload, JsonDefaults.Options); }
        catch (JsonException) { return null; }
    }
}
