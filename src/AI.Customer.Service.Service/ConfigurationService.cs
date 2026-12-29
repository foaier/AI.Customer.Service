using System.Text.Json;
using AI.Customer.Service.Api.Contracts;
using AI.Customer.Service.Common;
using AI.Customer.Service.Domain.Models;
using AI.Customer.Service.Domain.Ports;
using AI.Customer.Service.Service.Configuration;
using Microsoft.Extensions.Options;

namespace AI.Customer.Service.Service;

/// <summary>
/// 本地业务分组及日历的配置编排，不维护用户中心账号主数据。
/// </summary>
/// <param name="repository">
/// 配置 owner。
/// </param>
/// <param name="receptions">
/// 校验组成员移除时是否仍负责未结束接待。
/// </param>
/// <param name="followups">
/// 校验组成员移除时是否仍负责未结案的邮件工单。
/// </param>
/// <param name="transactions">
/// 共享本地事务。
/// </param>
/// <param name="accounts">
/// 事务外核验账号。
/// </param>
/// <param name="access">
/// 统一准入。
/// </param>
/// <param name="options">
/// 部署默认规则。
/// </param>
public sealed class ConfigurationService(IConfigurationRepository repository, IReceptionRepository receptions, IFollowupRepository followups, IUnitOfWork transactions,
    IAccountDirectory accounts, AccessService access, IOptions<CustomerServiceOptions> options)
{
    /// <summary>
    /// 未保存只读返回空配置，必须由管理员创建客服组后才能接收人工申请。
    /// </summary>
    public async Task<RoutingConfiguration> GetAsync(CancellationToken ct) =>
        await repository.RoutingAsync(ct) ?? Defaults();

    /// <summary>
    /// 核验全部外部账号后，在短事务内整体 CAS 保存组及路由。
    /// </summary>
    public async Task<RoutingConfiguration> SaveAsync(RoutingCommand command, CancellationToken ct)
    {
        ValidateRouting(command);
        var verified = new List<ReceptionGroup>();
        foreach (var group in command.Groups)
        {
            var members = new List<Member>();
            foreach (var member in group.Members)
            {
                members.Add(await accounts.RequireAsync(Guard.Text(member.AccountId, "账号"), ct));
            }
            verified.Add(group with { Members = members });
        }
        return await transactions.ExecuteAsync(async () =>
        {
            var value = await repository.RoutingAsync(ct);
            if ((value?.Version ?? 0) != command.Version)
            {
                throw BusinessException.Conflict("分组路由配置版本已变化");
            }
            foreach (var old in value?.Groups ?? [])
            {
                var replacement = verified.SingleOrDefault(group => group.Id == old.Id)
                    ?? throw BusinessException.Invalid("客服组不能直接删除，请停止接单并归档，以保留历史分组和通知记录");
                var removed = old.Members.Select(member => member.AccountId)
                    .Except(replacement.Members.Select(member => member.AccountId), StringComparer.Ordinal);
                foreach (var account in removed)
                {
                    if (await receptions.HasActiveReceptionAsync(old.Id, account, ct) ||
                        await followups.HasAssignedWorkAsync(old.Id, account, ct))
                        throw BusinessException.Conflict("客服仍负责未结束接待或未结案邮件工单，请先处理完成再移除成员");
                }
            }
            if (value is null)
            {
                value = new RoutingConfiguration { Id = "routing", Version = 0 };
                repository.AddRouting(value);
            }
            value.Groups = verified;
            value.Routes = command.Routes;
            value.Version++;
            return value;
        }, ct);
    }

    /// <summary>
    /// 读取正式日历，不存在时取得部署默认的独立副本。
    /// </summary>
    public async Task<CalendarPolicy> CalendarAsync(CancellationToken ct)
    {
        var value = await repository.CalendarAsync(ct);
        if (value is not null)
        {
            return value;
        }
        var fallback = JsonSerializer.Deserialize<CalendarPolicy>(JsonSerializer.Serialize(options.Value.Calendar, JsonDefaults.Options), JsonDefaults.Options)!;
        fallback.Id = "calendar";
        fallback.Version = 0;
        return fallback;
    }

    /// <summary>
    /// 整体保存组织日历，改变业务规则时强制更换业务版本。
    /// </summary>
    public Task<CalendarPolicy> SaveCalendarAsync(CalendarCommand command, CancellationToken ct)
    {
        var draft = ToCalendar(command);
        return transactions.ExecuteAsync(async () =>
        {
            var current = await repository.CalendarAsync(ct);
            if ((current?.Version ?? 0) != command.Version)
            {
                throw BusinessException.Conflict("营业日历版本已变化");
            }
            if (current is not null && current.CalendarVersion == draft.CalendarVersion &&
                (current.Zone != draft.Zone || current.Opens != draft.Opens || current.Closes != draft.Closes ||
                 !current.EffectiveWorkingDays().SequenceEqual(draft.EffectiveWorkingDays()) ||
                 !current.EffectiveSlots().SequenceEqual(draft.EffectiveSlots()) ||
                 !current.Overrides.OrderBy(x => x.Key).SequenceEqual(draft.Overrides.OrderBy(x => x.Key))))
            {
                throw BusinessException.Invalid("更改营业规则必须升级 calendarVersion");
            }
            if (current is null)
            {
                current = new CalendarPolicy { Id = "calendar", Version = 0 };
                repository.AddCalendar(current);
            }
            current.CalendarVersion = draft.CalendarVersion;
            current.Zone = draft.Zone;
            current.WorkingDays = draft.EffectiveWorkingDays().ToList();
            current.Slots = draft.EffectiveSlots().ToList();
            current.Opens = current.Slots[0].Opens;
            current.Closes = current.Slots[^1].Closes;
            current.Overrides = draft.Overrides;
            current.Version++;
            return current;
        }, ct);
    }

    /// <summary>
    /// 把严格 HTTP 草稿映射到独立日历规则，不读取身份字段。
    /// </summary>
    public static CalendarPolicy ToCalendar(CalendarCommand command)
    {
        var suppliedSlots = command.Slots;
        var opens = suppliedSlots is { Count: > 0 } ? suppliedSlots[0].Opens : command.Opens ?? "";
        var closes = suppliedSlots is { Count: > 0 } ? suppliedSlots[^1].Closes : command.Closes ?? "";
        var calendar = new CalendarPolicy
        {
            CalendarVersion = command.CalendarVersion,
            Zone = command.Zone,
            Opens = opens,
            Closes = closes,
            Overrides = command.Overrides ?? [],
            WorkingDays = command.WorkingDays,
            Slots = suppliedSlots?.Select(slot => new CalendarTimeSlot(slot.Opens, slot.Closes)).ToList()
        };
        calendar.Validate();
        calendar.WorkingDays = calendar.EffectiveWorkingDays().ToList();
        calendar.Slots = calendar.EffectiveSlots().ToList();
        calendar.Opens = calendar.Slots[0].Opens;
        calendar.Closes = calendar.Slots[^1].Closes;
        return calendar;
    }

    /// <summary>
    /// 返回尚未配置分组的只读草稿，读操作无数据库副作用。
    /// </summary>
    public static RoutingConfiguration Defaults() =>
        new()
        {
            Id = "routing",
            Version = 0,
            Groups = [],
            Routes = []
        };

    /// <summary>
    /// 为保存和预览统一校验组、关键词、成员唯一性及助手分配范围，不访问外部账号目录。
    /// </summary>
    public void ValidateRouting(RoutingCommand command)
    {
        if (command.Version < 0 || command.Groups is null || command.Routes is null || command.Groups.Count > 500 ||
            command.Groups.Any(g => g is null || g.Members is null || g.MatchKeywords is null ||
                g.ExcludedKeywords is null || g.Description is null || g.Name is null || g.AiInstructions is null || g.MatchMode is null) ||
            command.Groups.Select(g => g.Id).Distinct().Count() != command.Groups.Count ||
            command.Routes.Count > 1000 || command.Routes.Any(route => route is null))
        {
            throw BusinessException.Invalid("客服组或助手路由配置无效");
        }
        foreach (var group in command.Groups)
        {
            Guard.Text(group.Id, "业务组", 64);
            Guard.Text(group.Name, "组名称", 128);
            if (group.Description.Length > 500 || group.AiInstructions.Length > 4000 ||
                group.MatchMode is not ("ANY" or "ALL") || group.MatchKeywords.Count > 100 || group.ExcludedKeywords.Count > 100 ||
                group.MatchKeywords.Concat(group.ExcludedKeywords).Any(x => string.IsNullOrWhiteSpace(x) || x.Trim().Length > 64) ||
                group.MatchKeywords.Concat(group.ExcludedKeywords).Select(keyword => keyword.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() !=
                    group.MatchKeywords.Count + group.ExcludedKeywords.Count || group.Members.Count > 1000 ||
                group.Members.Any(member => member is null || string.IsNullOrWhiteSpace(member.AccountId) || member.AccountId.Length > 128) ||
                group.Members.Select(m => m.AccountId).Distinct().Count() != group.Members.Count)
            {
                throw BusinessException.Invalid("客服组规则、成员或组状态超出有效范围");
            }
        }
        if (command.Routes.Select(r => r.AssistantConfigId).Distinct().Count() != command.Routes.Count)
        {
            throw BusinessException.Invalid("助手路由重复");
        }
        foreach (var route in command.Routes)
        {
            access.RequireAssistant(route.AssistantConfigId);
            if (route.GroupIds is null || route.GroupIds.Count is < 1 or > 500 ||
                route.GroupIds.Distinct(StringComparer.Ordinal).Count() != route.GroupIds.Count ||
                string.IsNullOrWhiteSpace(route.DefaultGroupId) || !route.GroupIds.Contains(route.DefaultGroupId) ||
                route.GroupIds.Any(id => !command.Groups.Any(g => g.Id == id && g.Enabled && g.Members.Count > 0)))
            {
                throw BusinessException.Invalid("助手只能配置有有效成员的接待组，并须选择其中一个作为默认组");
            }
        }
    }
}
