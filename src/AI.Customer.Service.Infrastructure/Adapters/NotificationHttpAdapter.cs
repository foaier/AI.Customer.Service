using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using AI.Customer.Service.Common;
using AI.Customer.Service.Domain.Models;
using AI.Customer.Service.Domain.Ports;
using AI.Customer.Service.Infrastructure.Configuration;
using Microsoft.Extensions.Options;

namespace AI.Customer.Service.Infrastructure.Adapters;

/// <summary>
/// 企业微信机器人及邮件网关适配；发送前同时检查部署总开关和持久通知开关。
/// </summary>
public sealed class NotificationHttpAdapter(HttpClient http, IOptions<NotificationOptions> options,
    IConfigurationRepository configuration, IReceptionRepository reception) : INotificationPort
{
    /// <summary>
    /// 返回部署总开关；缺少配置时默认关闭所有外发。
    /// </summary>
    public bool Enabled => options.Value.Enabled;

    /// <summary>
    /// 启用按组织持久通知配置筛选任务，未启用组织不领取邮件和群通知任务。
    /// </summary>
    public bool UsePersistedNotificationConfiguration => Enabled;

    /// <summary>
    /// 根据邮件网关地址和审计转发配置返回可投递的 EMAIL、EMAIL_REPLY 及 EVENT 类型。
    /// </summary>
    public IReadOnlyCollection<string> SupportedKinds
    {
        get
        {
            if (!Enabled) return [];
            var kinds = new List<string>();
            if (!string.IsNullOrWhiteSpace(options.Value.Endpoint)) kinds.AddRange(["EMAIL", "EMAIL_REPLY"]);
            if (options.Value.EventsEnabled && !string.IsNullOrWhiteSpace(options.Value.EventsEndpoint)) kinds.Add("EVENT");
            return kinds;
        }
    }

    /// <summary>
    /// 复核任务对应的通知配置，按邮件、审计或群通知协议发送，并校验供应商明确受理。
    /// </summary>
    public async Task SendAsync(ReliableTask task, CancellationToken ct)
    {
        if (!Enabled) throw new NotificationDeliveryException("CONFIG_DISABLED", true);
        if (task.Kind == "EVENT")
        {
            if (!SupportedKinds.Contains("EVENT")) throw new NotificationDeliveryException("CONFIG_DISABLED", true);
            await SendGatewayAsync(task, options.Value.EventsEndpoint, ct);
            return;
        }
        var settings = await configuration.ChatNotificationAsync(ct);
        if (settings?.Enabled != true) throw new NotificationDeliveryException("CONFIG_DISABLED", true);
        if (task.Kind is "EMAIL" or "EMAIL_REPLY")
        {
            await SendGatewayAsync(task, options.Value.Endpoint, ct);
            return;
        }
        if (task.Kind is not ("HANDOFF_NOTIFY" or "INTERNAL")) throw new NotificationDeliveryException("CHANNEL_INVALID", false);
        HandoffNotificationSnapshot snapshot;
        if (task.Kind == "HANDOFF_NOTIFY")
        {
            try { snapshot = JsonSerializer.Deserialize<HandoffNotificationSnapshot>(task.Payload, JsonDefaults.Options)!; }
            catch (JsonException) { throw new NotificationDeliveryException("SNAPSHOT_INVALID", false); }
            if (snapshot is null || snapshot.Provider != "WECOM_ROBOT")
                throw new NotificationDeliveryException("CONFIG_PROVIDER_MISMATCH", false);
        }
        else
        {
            var episode = await reception.EpisodeAsync(task.Scope, task.EpisodeId, ct)
                ?? throw new NotificationDeliveryException("EPISODE_MISSING", false);
            var routing = await configuration.RoutingAsync(ct);
            var group = routing?.Groups.SingleOrDefault(item => item.Id == episode.GroupId)
                ?? throw new NotificationDeliveryException("GROUP_MISSING", false);
            var hook = settings.GroupHooks.GetValueOrDefault(group.Id);
            if (hook?.HookId is null) throw new NotificationDeliveryException("CONFIG_GROUP_HOOK_MISSING", false);
            snapshot = new("WECOM_ROBOT", group.Id, group.Name, hook.Version, settings.PublicBaseUrl, episode.RequestedAt, null, null, null);
        }
        var text = HandoffNotificationText.Render(task, snapshot);
        var currentHook = settings.GroupHooks.GetValueOrDefault(snapshot.GroupId);
        if (currentHook?.HookId is null || !Regex.IsMatch(currentHook.HookId, "\\A[A-Za-z0-9_-]{10,200}\\z"))
            throw new NotificationDeliveryException("CONFIG_WECOM_HOOK_ID_INVALID", false);
        if (currentHook.Version != snapshot.GroupHookVersion)
            throw new NotificationDeliveryException("GROUP_HOOK_CHANGED", false);
        await PostAsync(task, new Uri("https://qyapi.weixin.qq.com/cgi-bin/webhook/send?key=" + Uri.EscapeDataString(currentHook.HookId)),
            new { msgtype = "text", text = new { content = text } }, "WECOM_ROBOT", null, ct);
    }

    /// <summary>
    /// 向当前有效客服组发送不含访客资料的配置测试消息。
    /// </summary>
    public async Task SendTestGroupAsync(string groupId, CancellationToken ct)
    {
        if (!Enabled) throw new NotificationDeliveryException("CONFIG_DISABLED", false);
        var settings = await configuration.ChatNotificationAsync(ct);
        if (settings?.Enabled != true) throw new NotificationDeliveryException("CONFIG_DISABLED", false);
        var routing = await configuration.RoutingAsync(ct);
        var group = routing?.Groups.SingleOrDefault(item => item.Id == groupId && item.Enabled)
            ?? throw new NotificationDeliveryException("GROUP_MISSING", false);
        var hook = settings.GroupHooks.GetValueOrDefault(groupId);
        if (hook?.HookId is null) throw new NotificationDeliveryException("CONFIG_GROUP_HOOK_MISSING", false);
        var task = new ReliableTask { EventKey = "notification-test:" + Guard.Id("test"), TraceId = Guard.Id("trace") };
        var content = "【客服组通知测试】\n接收组：" + group.Name + "\n配置已生效。";
        await PostAsync(task, new Uri("https://qyapi.weixin.qq.com/cgi-bin/webhook/send?key=" + Uri.EscapeDataString(hook.HookId)),
            new { msgtype = "text", text = new { content } }, "WECOM_ROBOT", null, ct);
    }

    /// <summary>
    /// 邮件及审计网关仍由部署提供地址和认证，JSON 受理必须明确为 true。
    /// </summary>
    private Task SendGatewayAsync(ReliableTask task, string endpoint, CancellationToken ct)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http") || uri.UserInfo.Length > 0)
            throw new NotificationDeliveryException("CONFIG_GATEWAY_MISSING", false);
        return PostAsync(task, uri, new
        {
            task.EventKey,
            task.Kind,
            sessionId = task.ConversationId,
            task.EpisodeId,
            task.TraceId,
            payload = JsonSerializer.Deserialize<JsonElement>(task.Payload)
        }, "GATEWAY", options.Value.Authorization, ct);
    }

    /// <summary>
    /// 发送到已验证地址且不跟随跳转，响应正文和凭据不进入异常或日志。
    /// </summary>
    private async Task PostAsync(ReliableTask task, Uri endpoint, object payload, string provider, string? authorization, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.TryAddWithoutValidation("Idempotency-Key", task.EventKey);
        request.Headers.TryAddWithoutValidation("X-Trace-Id", task.TraceId);
        if (!string.IsNullOrEmpty(authorization))
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        request.Content = JsonContent.Create(payload, options: JsonDefaults.Options);
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
            throw new NotificationDeliveryException(provider + "_HTTP_REJECTED", true);
        JsonElement receipt;
        try { receipt = await response.Content.ReadFromJsonAsync<JsonElement>(JsonDefaults.Options, ct); }
        catch (JsonException) { throw new NotificationDeliveryException(provider + "_RESPONSE_INVALID", true); }
        if (receipt.ValueKind != JsonValueKind.Object) throw new NotificationDeliveryException(provider + "_RESPONSE_INVALID", false);
        if (provider == "WECOM_ROBOT")
        {
            if (!receipt.TryGetProperty("errcode", out var code) || code.ValueKind != JsonValueKind.Number || !code.TryGetInt32(out var number) || number != 0)
                throw new NotificationDeliveryException("WECOM_NOT_ACCEPTED", true);
        }
        else if (!receipt.TryGetProperty("accepted", out var accepted) || accepted.ValueKind != JsonValueKind.True)
            throw new NotificationDeliveryException("GATEWAY_NOT_ACCEPTED", true);
    }
}
