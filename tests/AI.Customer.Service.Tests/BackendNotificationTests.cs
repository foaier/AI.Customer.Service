using System.Net;
using System.Text;
using System.Text.Json;
using AI.Customer.Service.Common;
using AI.Customer.Service.Domain.Models;
using AI.Customer.Service.Domain.Ports;
using AI.Customer.Service.Infrastructure.Adapters;
using AI.Customer.Service.Infrastructure.Configuration;
using AI.Customer.Service.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static AI.Customer.Service.Tests.TestApplication;

namespace AI.Customer.Service.Tests;

public sealed partial class WorkflowTests
{
    /// <summary>
    /// 当前动态客服组配置合法企微机器人标识，测试不连接真实群。
    /// </summary>
    private static Dictionary<string, string?> NotificationGroups() => new() { ["group_test_support"] = "support-hook-123" };

    /// <summary>
    /// 部署和持久开关都启用才登记通知；关闭期间创建的接待在重新启用后也不会补发。
    /// </summary>
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public async Task NotificationRequiresBothSwitches(bool deploymentEnabled, bool enabled)
    {
        await application.ConfigureAsync();
        application.Notification.Enabled = deploymentEnabled;
        application.Notification.UsePersistedNotificationConfiguration = true;
        using var manager = application.Client("agent-a");
        var settings = await SendAsync(manager, HttpMethod.Put, ChatConfigPath, new
        {
            version = 0,
            enabled,
            publicBaseUrl = "https://support.example.com",
            groupHooks = NotificationGroups()
        });
        Assert.AreEqual(deploymentEnabled, settings.GetProperty("deploymentEnabled").GetBoolean());
        using var visitor = application.Client();
        await RequestAsync(visitor, await SessionAsync(visitor));
        await RunWorkerAsync();
        var expected = deploymentEnabled && enabled ? 1 : 0;
        await using (var scope = application.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CustomerServiceDbContext>();
            Assert.AreEqual(1, await db.Set<Episode>().CountAsync());
            Assert.AreEqual(expected, await db.Set<ReliableTask>().CountAsync(x => x.Kind == "HANDOFF_NOTIFY"));
        }
        Assert.AreEqual(expected, application.Notification.Accepted.Count);
        application.Notification.Enabled = true;
        await SendAsync(manager, HttpMethod.Put, ChatConfigPath, new { version = 1, enabled = true, groupHooks = NotificationGroups() });
        await RunWorkerAsync();
        Assert.AreEqual(expected, application.Notification.Accepted.Count);
    }

    /// <summary>
    /// 配置缺省关闭，直接调用适配器也不能绕过开关；开启后仅发送企微并要求明确受理。
    /// </summary>
    [TestMethod]
    public async Task NotificationAdapterDefaultsOffAndOnlyUsesWeCom()
    {
        await application.ConfigureAsync();
        using var manager = application.Client("agent-a");
        await SendAsync(manager, HttpMethod.Put, ChatConfigPath, new
        {
            version = 0,
            enabled = true,
            publicBaseUrl = "https://support.example.com",
            groupHooks = NotificationGroups()
        });
        using var visitor = application.Client();
        await RequestAsync(visitor, await SessionAsync(visitor));
        await using var scope = application.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CustomerServiceDbContext>();
        var task = await db.Set<ReliableTask>().SingleAsync(x => x.Kind == "HANDOFF_NOTIFY");
        var sends = 0;
        using var http = new HttpClient(new ChatHandler(async request =>
        {
            sends++;
            Assert.AreEqual("https://qyapi.weixin.qq.com", request.RequestUri!.GetLeftPart(UriPartial.Authority));
            Assert.AreEqual("/cgi-bin/webhook/send", request.RequestUri.AbsolutePath);
            Assert.IsNull(request.Headers.Authorization);
            Assert.IsFalse(request.Headers.Contains("X-API-Key"));
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.AreEqual("text", body.RootElement.GetProperty("msgtype").GetString());
            StringAssert.Contains(body.RootElement.GetProperty("text").GetProperty("content").GetString(), "/b/inbox?");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"errcode\":0}") };
        }));
        var options = new NotificationOptions { Endpoint = "https://gateway.invalid", EventsEnabled = true, EventsEndpoint = "https://events.invalid" };
        var adapter = new NotificationHttpAdapter(http, Options.Create(options),
            scope.ServiceProvider.GetRequiredService<IConfigurationRepository>(), scope.ServiceProvider.GetRequiredService<IReceptionRepository>());
        Assert.IsFalse(adapter.Enabled);
        Assert.IsFalse(adapter.UsePersistedNotificationConfiguration);
        Assert.AreEqual(0, adapter.SupportedKinds.Count);
        foreach (var kind in new[] { "HANDOFF_NOTIFY", "INTERNAL", "EMAIL", "EMAIL_REPLY", "EVENT" })
        {
            var error = await Assert.ThrowsExactlyAsync<NotificationDeliveryException>(() => adapter.SendAsync(new ReliableTask { Kind = kind }, default));
            Assert.AreEqual("CONFIG_DISABLED", error.Code);
        }
        Assert.AreEqual(0, sends);
        options.Enabled = true;
        await adapter.SendAsync(task, default);
        Assert.AreEqual(1, sends);
        var snapshot = JsonSerializer.Deserialize<HandoffNotificationSnapshot>(task.Payload, JsonDefaults.Options)!;
        task.Payload = JsonSerializer.Serialize(snapshot with { Provider = "RETIRED" }, JsonDefaults.Options);
        Assert.AreEqual("CONFIG_PROVIDER_MISMATCH", (await Assert.ThrowsExactlyAsync<NotificationDeliveryException>(() => adapter.SendAsync(task, default))).Code);
        Assert.AreEqual(1, sends);
    }

    /// <summary>
    /// 即时登记一次；关闭不耗次数；永久失败可按原周期人工恢复；取消后旧命令不能重放。
    /// </summary>
    [TestMethod]
    public async Task ImmediateNotificationIsIdempotentPausedAndManuallyRecoverable()
    {
        await application.ConfigureAsync();
        application.Notification.UsePersistedNotificationConfiguration = true;
        using var agent = application.Client("agent-a");
        await SendAsync(agent, HttpMethod.Put, ChatConfigPath, new { version = 0, enabled = true, publicBaseUrl = "https://support.example.com", groupHooks = NotificationGroups() });
        using var visitor = application.Client();
        var id = await SessionAsync(visitor);
        var first = await RequestAsync(visitor, id, "first");
        await RequestAsync(visitor, id, "first");
        application.Clock.Advance(TimeSpan.FromMinutes(5));
        await GetAsync(visitor, VisitorPath(id) + "/waiting");
        await SendAsync(agent, HttpMethod.Put, ChatConfigPath, new { version = 1, enabled = false, groupHooks = NotificationGroups() });
        await RunWorkerAsync();
        await using (var scope = application.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CustomerServiceDbContext>();
            var task = await db.Set<ReliableTask>().SingleAsync(x => x.Kind == "HANDOFF_NOTIFY");
            Assert.AreEqual(0, task.Attempts);
            Assert.AreEqual(DeliveryState.PENDING, task.State);
            Assert.IsFalse(await db.Set<ReliableTask>().AnyAsync(x => x.Kind == "INTERNAL"));
        }
        await SendAsync(agent, HttpMethod.Put, ChatConfigPath, new { version = 2, enabled = true, groupHooks = NotificationGroups() });
        application.Notification.Enabled = false;
        await RunWorkerAsync();
        await using (var scope = application.Services.CreateAsyncScope())
        {
            var task = await scope.ServiceProvider.GetRequiredService<CustomerServiceDbContext>().Set<ReliableTask>().SingleAsync(x => x.Kind == "HANDOFF_NOTIFY");
            Assert.AreEqual(0, task.Attempts);
            Assert.AreEqual(DeliveryState.PENDING, task.State);
        }
        Assert.AreEqual(0, application.Notification.Accepted.Count);
        application.Notification.Enabled = true;
        application.Notification.Failure = new("CONFIG_PROVIDER_MISMATCH", false);
        await RunWorkerAsync();
        await using (var scope = application.Services.CreateAsyncScope())
        {
            var task = await scope.ServiceProvider.GetRequiredService<CustomerServiceDbContext>().Set<ReliableTask>().SingleAsync(x => x.Kind == "HANDOFF_NOTIFY");
            Assert.AreEqual(DeliveryState.DEAD, task.State);
            Assert.AreEqual(1, task.Attempts);
        }
        var retryPath = AgentPath(id) + "/notifications/retry";
        await SendAsync(agent, HttpMethod.Post, retryPath, new { });
        application.Notification.Failure = new("WECOM_ROBOT_HTTP_REJECTED", true);
        await RunWorkerAsync();
        await using (var scope = application.Services.CreateAsyncScope())
        {
            var task = await scope.ServiceProvider.GetRequiredService<CustomerServiceDbContext>().Set<ReliableTask>().SingleAsync(x => x.Kind == "HANDOFF_NOTIFY");
            Assert.AreEqual(DeliveryState.PENDING, task.State);
            Assert.IsTrue(task.DueAt > application.Clock.GetLocalNow().LocalDateTime);
        }
        application.Clock.Advance(TimeSpan.FromSeconds(5));
        application.Notification.Failure = null;
        await RunWorkerAsync();
        await SendAsync(visitor, HttpMethod.Post, VisitorPath(id) + "/reception/cancel", new { requestId = "cancel", expectedVersion = first.GetProperty("version").GetInt64() });
        await SendAsync(visitor, HttpMethod.Post, VisitorPath(id) + "/handoffs", new { requestId = "first", email = "visitor@example.com" }, HttpStatusCode.Conflict);
        var next = await RequestAsync(visitor, id, "second");
        Assert.AreNotEqual(first.GetProperty("episodeId").GetString(), next.GetProperty("episodeId").GetString());
        await using var finalScope = application.Services.CreateAsyncScope();
        Assert.AreEqual(2, await finalScope.ServiceProvider.GetRequiredService<CustomerServiceDbContext>().Set<ReliableTask>().CountAsync(x => x.Kind == "HANDOFF_NOTIFY"));
    }

    /// <summary>
    /// 中文和 emoji 摘要裁剪遵守 UTF-8 字节上限，完整链接始终保留。
    /// </summary>
    [TestMethod]
    public void NotificationTextRetainsCompleteLinksAndUnicode()
    {
        var task = new ReliableTask { AssistantConfigId = "assistant-a", ConversationId = "conversation-a" };
        var text = HandoffNotificationText.Render(task, new("WECOM_ROBOT", "group_finance", "财务客服组", 1, "https://support.example.com", DateTime.Now.AddMinutes(-3), "zh-CN",
            string.Concat(Enumerable.Repeat("发票😀", 1000)), new string('答', 2000)));
        Assert.IsFalse(text.Contains("已等待"));
        Assert.IsTrue(Encoding.UTF8.GetByteCount(text) <= 2048);
        Assert.IsFalse(text.Contains('\uFFFD'));
        StringAssert.Contains(text, "财务客服组");
        StringAssert.Contains(text, "😀");
        Assert.AreEqual(2, text.Split("https://support.example.com/b/inbox?assistantConfigId=assistant-a&conversationId=conversation-a").Length - 1);
    }

    /// <summary>
    /// 自定义组名称、已填写联系邮箱和企微链接按安全文本展示。
    /// </summary>
    [TestMethod]
    public void NotificationTextShowsContactAndEscapesMarkdown()
    {
        var task = new ReliableTask { AssistantConfigId = "assistant-a", ConversationId = "conversation-a" };
        var snapshot = new HandoffNotificationSnapshot("WECOM_ROBOT", "group_other", "其他客服组", 1, "https://support.example.com", DateTime.Now, "zh-CN", "问题摘要", null,
            "person_[a]@example.com");

        var text = HandoffNotificationText.Render(task, snapshot);

        StringAssert.Contains(text, "其他客服组");
        StringAssert.Contains(text, "person\\_\\[a\\]@example.com");
        StringAssert.Contains(text, "[接手对话](https://support.example.com/b/inbox?");
        Assert.IsFalse(snapshot.ToString().Contains("person_[a]@example.com", StringComparison.Ordinal));
    }

    /// <summary>
    /// 动态组可携带匹配词和识别提示词，路由命令不再接受固定类别字段。
    /// </summary>
    [TestMethod]
    public async Task DynamicGroupsExposeEditableRoutingRules()
    {
        await application.ConfigureAsync();
        using var agent = application.Client("agent-a");
        var value = await GetAsync(agent, "/api/customer-service/configuration");
        var group = value.GetProperty("groups").EnumerateArray().Single();
        Assert.AreEqual("group_test_support", group.GetProperty("id").GetString());
        Assert.AreEqual("ANY", group.GetProperty("matchMode").GetString());
        Assert.IsTrue(group.TryGetProperty("aiInstructions", out _));
        Assert.IsFalse(group.TryGetProperty("category", out _));
        await SendAsync(agent, HttpMethod.Put, "/api/customer-service/configuration", new
        {
            version = value.GetProperty("version").GetInt64(),
            groups = Array.Empty<object>(),
            routes = Array.Empty<object>()
        }, HttpStatusCode.BadRequest);
        var stale = value.GetRawText().Replace("groupIds", "groups", StringComparison.Ordinal);
        using var body = JsonDocument.Parse(stale);
        await SendAsync(agent, HttpMethod.Put, "/api/customer-service/configuration", body.RootElement, HttpStatusCode.BadRequest);
    }
}
