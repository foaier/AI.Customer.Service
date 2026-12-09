using AI.Customer.Service.Api.Contracts;
using AI.Customer.Service.Common;
using AI.Customer.Service.Domain.Models;
using AI.Customer.Service.Domain.Ports;
using AI.Customer.Service.Service;
using AI.Customer.Service.Web.Security;
using Microsoft.AspNetCore.Mvc;

namespace AI.Customer.Service.Web.Controllers;

/// <summary>
/// 组织分组、正式日历及外部候选目录 HTTP Adapter。
/// </summary>
/// <param name="request"> 组织设置权限 </param>
/// <param name="configuration">
/// 本地配置应用端口
/// </param>
/// <param name="accounts"> 外部账号只读目录 </param>
/// <param name="routing"> 动态客服组识别和分配 </param>
/// <param name="access"> 可信助手范围 </param>
/// <param name="notifications">
/// 企业微信推送开关与群配置。
/// </param>
public sealed class ConfigurationController(RequestAccess request, ConfigurationService configuration,
    IAccountDirectory accounts, GroupRoutingService routing, AccessService access, ChatNotificationService notifications) : CustomerServiceControllerBase(request)
{
    /// <summary>
    /// 只读返回动态客服组配置，不自动创建成员或授予接待权限。
    /// </summary>
    [HttpGet("configuration")]
    public async Task<object> Get(CancellationToken ct)
    {
        await RequestAccess.ManagerAsync(ct);
        return Success(RoutingView(await configuration.GetAsync(Actor, ct)));
    }

    /// <summary>
    /// 核验外部成员后整体 CAS 保存。
    /// </summary>
    [HttpPut("configuration")]
    public async Task<object> Save(RoutingCommand command, CancellationToken ct)
    {
        await RequestAccess.ManagerAsync(ct);
        return Success(RoutingView(await configuration.SaveAsync(Actor, command, ct)));
    }

    /// <summary>
    /// 组织管理员读取消息推送开关和企微群配置。
    /// </summary>
    [HttpGet("configuration/chat-notifications")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<object> ChatNotification(CancellationToken ct)
    {
        await RequestAccess.ManagerAsync(ct);
        var settings = await notifications.GetAsync(Actor, ct);
        var routing = await configuration.GetAsync(Actor, ct);
        return Success(notifications.View(settings, routing.Groups));
    }

    /// <summary>
    /// 按版本更新消息推送开关、客服站点和动态客服组通知接收人。
    /// </summary>
    [HttpPut("configuration/chat-notifications")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<object> SaveChatNotification(ChatNotificationCommand command, CancellationToken ct)
    {
        await RequestAccess.ManagerAsync(ct);
        var settings = await notifications.SaveAsync(Actor, command, ct);
        var routing = await configuration.GetAsync(Actor, ct);
        return Success(notifications.View(settings, routing.Groups));
    }

    /// <summary>
    /// 向已配置接收人的动态客服组发送不含访客资料的测试通知。
    /// </summary>
    [HttpPost("configuration/chat-notifications/{groupId}/test")]
    public async Task<object> TestGroupNotification(string groupId, CancellationToken ct)
    {
        await RequestAccess.ManagerAsync(ct);
        await notifications.TestGroupAsync(Actor, groupId, ct);
        return Success(new { sent = true });
    }

    /// <summary>
    /// 读取单个动态客服组最近的通知投递状态和安全错误码。
    /// </summary>
    [HttpGet("configuration/chat-notifications/deliveries")]
    public async Task<object> NotificationDeliveries(string groupId, CancellationToken ct)
    {
        await RequestAccess.ManagerAsync(ct);
        return Success(await notifications.DeliveriesAsync(Actor, groupId, ct));
    }

    /// <summary>
    /// 使用当前客服组接收人重试指定通知死信并记录管理员操作。
    /// </summary>
    [HttpPost("configuration/chat-notifications/retry")]
    public async Task<object> RetryNotification(NotificationRetryCommand command, CancellationToken ct)
    {
        await RequestAccess.ManagerAsync(ct);
        return Success(await notifications.RetryAsync(Actor, command, ct));
    }

    /// <summary>
    /// 正式只读外部人员候选组，不返回手机号或邮箱。
    /// </summary>
    [HttpGet("configuration/directory/groups")]
    public async Task<object> Groups(CancellationToken ct, string? keyword = null, string? afterCursor = null, int limit = 100)
    {
        await RequestAccess.ManagerAsync(ct);
        var page = await accounts.GroupsAsync(keyword, afterCursor, limit, ct);
        return Success(new { page.Status, groups = page.Items.Select(x => new { id = x.GroupId, groupId = x.GroupId, name = x.Name }), page.NextCursor, page.HasMore });
    }

    /// <summary>
    /// 外部组归属核验后返回最小账号候选。
    /// </summary>
    [HttpGet("configuration/directory/accounts")]
    public async Task<object> Accounts(string groupId, CancellationToken ct, string? keyword = null, string? afterCursor = null, int limit = 50)
    {
        await RequestAccess.ManagerAsync(ct);
        var page = await accounts.AccountsAsync(groupId, keyword, afterCursor, limit, ct);
        return Success(new { page.Status, candidates = page.Items, page.NextCursor, page.HasMore });
    }

    /// <summary>
    /// 预览组关键词和大模型规则，不创建人工申请。
    /// </summary>
    [HttpPost("configuration/preview")]
    public async Task<object> Preview(RoutingPreview command, CancellationToken ct)
    {
        await RequestAccess.ManagerAsync(ct);
        var assistant = access.RequireAssistant(Actor, command.AssistantConfigId);
        var scope = new Scope("preview", assistant.Id);
        var config = await configuration.GetAsync(Actor, ct);
        if (command.Groups is not null || command.Route is not null)
        {
            var groups = command.Groups;
            var route = command.Route;
            ValidatePreviewDraft(groups, route, assistant.Id);
            config.Groups = groups!;
            config.Routes = config.Routes.Where(item => item.AssistantConfigId != assistant.Id).Append(route!).ToList();
        }
        var result = await routing.ResolveAsync(config, scope, Guard.Text(command.Context?.Trim(), "上下文", 16000), ct);
        return Success(new
        {
            groupId = result.Group.Id,
            groupName = result.Group.Name,
            confidence = result.Classification.Confidence,
            source = result.Classification.Source,
            usedDefaultGroup = result.UsedDefault,
            configVersion = config.Version
        });
    }

    /// <summary>
    /// 校验未保存的路由预览草稿，确保候选组和默认组均可安全参与分配。
    /// </summary>
    private static void ValidatePreviewDraft(List<ReceptionGroup>? groups, AssistantRoute? route, string assistantId)
    {
        if (groups is null || route is null || groups.Count is < 1 or > 500 || route.AssistantConfigId != assistantId ||
            route.GroupIds is null || route.GroupIds.Count is < 1 or > 500 ||
            route.GroupIds.Distinct(StringComparer.Ordinal).Count() != route.GroupIds.Count ||
            string.IsNullOrWhiteSpace(route.DefaultGroupId) || !route.GroupIds.Contains(route.DefaultGroupId) ||
            groups.Any(group => group is null || group.Members is null || group.MatchKeywords is null || group.ExcludedKeywords is null ||
                string.IsNullOrWhiteSpace(group.Id) || group.Id.Length > 64 || string.IsNullOrWhiteSpace(group.Name) || group.Name.Length > 128 ||
                group.Description is null || group.Description.Length > 500 || group.AiInstructions is null || group.AiInstructions.Length > 4000 ||
                group.MatchMode is not ("ANY" or "ALL") || group.MatchKeywords.Count > 100 || group.ExcludedKeywords.Count > 100 ||
                group.MatchKeywords.Concat(group.ExcludedKeywords).Any(keyword => string.IsNullOrWhiteSpace(keyword) || keyword.Trim().Length > 64) ||
                group.Members.Count > 1000 || group.Members.Any(member => member is null || string.IsNullOrWhiteSpace(member.AccountId))) ||
            groups.Select(group => group.Id).Distinct(StringComparer.Ordinal).Count() != groups.Count ||
            route.GroupIds.Any(id => !groups.Any(group => group.Id == id && group.Enabled && group.Members.Count > 0)))
        {
            throw BusinessException.Invalid("测试配置必须包含有效组成员和默认接待组");
        }
    }

    /// <summary>
    /// 读取持久组织日历，无配置则使用部署缺省。
    /// </summary>
    [HttpGet("configuration/calendar")]
    public async Task<object> Calendar(CancellationToken ct)
    {
        await RequestAccess.ManagerAsync(ct);
        return Success(CalendarView(await configuration.CalendarAsync(ct)));
    }

    /// <summary>
    /// 保存正式日历，不影响已冻结等待周期。
    /// </summary>
    [HttpPost("configuration/calendar")]
    public async Task<object> SaveCalendar(CalendarCommand command, CancellationToken ct)
    {
        await RequestAccess.ManagerAsync(ct);
        return Success(CalendarView(await configuration.SaveCalendarAsync(Actor, command, ct)));
    }

    /// <summary>
    /// 仅预览指定时刻，不改变时钟或持久配置。
    /// </summary>
    [HttpPost("configuration/calendar/preview")]
    public async Task<object> PreviewCalendar(CalendarPreview command, CancellationToken ct)
    {
        await RequestAccess.ManagerAsync(ct);
        return Success(ConfigurationService.ToCalendar(command.Calendar).Evaluate(command.At.LocalDateTime));
    }

    /// <summary>
    /// 配置仅返回业务字段，不包含基础设施键。
    /// </summary>
    private static object RoutingView(RoutingConfiguration value) => new { value.Version, value.Groups, value.Routes };

    /// <summary>
    /// 日历不返回数据库主键和内部归属副本。
    /// </summary>
    private static object CalendarView(CalendarPolicy value)
    {
        value.Validate();
        var slots = value.EffectiveSlots();
        return new
        {
            value.Version,
            value.CalendarVersion,
            value.Zone,
            opens = slots.Count == 1 ? slots[0].Opens : null,
            closes = slots.Count == 1 ? slots[0].Closes : null,
            workingDays = value.EffectiveWorkingDays(),
            slots,
            value.Overrides
        };
    }
}
