using AI.Customer.Service.Domain.Models;
using AI.Customer.Service.Domain.Ports;

namespace AI.Customer.Service.Service;

/// <summary>
/// 启用消息推送后，在新 REQUESTED 事务内登记一次企微通知。
/// </summary>
public sealed class HandoffNotificationService(IConfigurationRepository configuration, IConversationRepository conversations,
    IAssistantRegistry assistants, IReceptionRepository reception, CommandJournal journal, INotificationPort notification)
{
    /// <summary>
    /// 两级开关均启用才读取摘要并登记任务；企微 Hook ID 仅在投递时读取，不进入任务快照。
    /// </summary>
    public async Task EnqueueAsync(Episode episode, CancellationToken ct)
    {
        if (!notification.Enabled || episode.Status != EpisodeStatus.REQUESTED) return;
        var settings = await configuration.ChatNotificationAsync(ct);
        if (settings?.Enabled != true) return;
        var routing = await configuration.RoutingAsync(ct);
        var group = routing?.Groups.SingleOrDefault(item => item.Id == episode.GroupId);
        if (group is null || !settings.GroupHooks.TryGetValue(episode.GroupId, out var hook) || hook.HookId is null) return;
        var history = await conversations.TurnsAsync(episode.Scope, 12, ct);
        var waiting = await reception.WaitingAsync(episode.Scope, episode.Id, ct);
        var snapshot = new HandoffNotificationSnapshot("WECOM_ROBOT", group.Id, group.Name, hook.Version,
            settings.PublicBaseUrl, episode.RequestedAt,
            assistants.Require(episode.AssistantConfigId).Language,
            history.LastOrDefault()?.UserContent, history.LastOrDefault(x => x.Status == "SUCCEEDED")?.AssistantContent, waiting?.Email);
        await journal.EnqueueAsync(episode.Scope, episode.PrincipalId, episode.Id, "HANDOFF_NOTIFY", "handoff-requested:" + episode.Id,
            snapshot, episode.TraceId, ct);
    }
}
