using System.Net;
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
    private const string ChatConfigPath = "/api/customer-service/configuration/chat-notifications";
    private const string TestGroupId = "group_test_support";

    /// <summary>
    /// 动态组 Hook 按组保存并进行版本比较，读取只返回掩码而不泄露机器人凭据。
    /// </summary>
    [TestMethod]
    public async Task ChatNotificationConfigurationIsScopedAndVersioned()
    {
        await application.ConfigureAsync();
        using var manager = application.Client("agent-a");
        var initial = await GetAsync(manager, ChatConfigPath);
        Assert.AreEqual(0L, initial.GetProperty("version").GetInt64());
        Assert.IsFalse(initial.GetProperty("enabled").GetBoolean());
        Assert.IsTrue(initial.GetProperty("groups").EnumerateArray().Any(group => group.GetProperty("id").GetString() == TestGroupId));
        await SendAsync(manager, HttpMethod.Put, ChatConfigPath,
            new { version = 0, groupHooks = new Dictionary<string, string?> { ["fixed-finance"] = "finance-hook-123" } }, HttpStatusCode.BadRequest);
        await SendAsync(manager, HttpMethod.Put, ChatConfigPath,
            new { version = 0, groupHooks = new Dictionary<string, string?> { [TestGroupId] = "https://example.invalid/?key=secret" } }, HttpStatusCode.BadRequest);
        await SendAsync(manager, HttpMethod.Put, ChatConfigPath,
            new { version = 0, groupHooks = new Dictionary<string, string?>(), apiToken = "removed-token" }, HttpStatusCode.BadRequest);

        var hooks = new Dictionary<string, string?> { [TestGroupId] = "support-hook-123" };
        var saved = await SendAsync(manager, HttpMethod.Put, ChatConfigPath, new { version = 0, groupHooks = hooks });
        var group = saved.GetProperty("groups").EnumerateArray().Single(item => item.GetProperty("id").GetString() == TestGroupId);
        Assert.AreEqual("••••-123", group.GetProperty("maskedHook").GetString());
        Assert.IsFalse(saved.GetRawText().Contains("support-hook-123", StringComparison.Ordinal));
        await SendAsync(manager, HttpMethod.Put, ChatConfigPath, new { version = 0, groupHooks = hooks }, HttpStatusCode.Conflict);
        var reloaded = await GetAsync(manager, ChatConfigPath);
        Assert.AreEqual(saved.GetRawText(), reloaded.GetRawText());

        hooks[TestGroupId] = "";
        var cleared = await SendAsync(manager, HttpMethod.Put, ChatConfigPath, new { version = 1, groupHooks = hooks });
        Assert.IsFalse(cleared.GetProperty("groups").EnumerateArray().Single(item => item.GetProperty("id").GetString() == TestGroupId)
            .GetProperty("hookConfigured").GetBoolean());
        using var sameAccount = application.Client("agent-a");
        await GetAsync(sameAccount, ChatConfigPath);
        application.DirectoryPort.Disabled.Add("agent-a");
        await SendAsync(manager, HttpMethod.Put, ChatConfigPath, new { version = 2, groupHooks = hooks }, HttpStatusCode.Forbidden);
    }

    /// <summary>
    /// 新申请通知冻结动态客服组和 Hook 版本，接收方变更后旧任务停止投递。
    /// </summary>
    [TestMethod]
    public async Task NotificationUsesAssignedDynamicGroupAndRequiresWeComReceipt()
    {
        await application.ConfigureAsync();
        using var manager = application.Client("agent-a");
        await SendAsync(manager, HttpMethod.Put, ChatConfigPath, new
        {
            version = 0,
            enabled = true,
            publicBaseUrl = "https://support.example.com",
            groupHooks = new Dictionary<string, string?> { [TestGroupId] = "support-hook-123" }
        });
        using var visitor = application.Client();
        var id = await SessionAsync(visitor);
        await RequestAsync(visitor, id);
        await using var scope = application.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CustomerServiceDbContext>();
        var episode = await db.Set<Episode>().SingleAsync();
        Assert.AreEqual(TestGroupId, episode.GroupId);
        var task = await db.Set<ReliableTask>().SingleAsync(item => item.Kind == "HANDOFF_NOTIFY");
        var accepted = false;
        var sent = 0;
        using var http = new HttpClient(new ChatHandler(async request =>
        {
            sent++;
            Assert.AreEqual("https://qyapi.weixin.qq.com/cgi-bin/webhook/send?key=support-hook-123", request.RequestUri!.AbsoluteUri);
            Assert.IsNull(request.Headers.Authorization);
            Assert.AreEqual(task.EventKey, request.Headers.GetValues("Idempotency-Key").Single());
            using var payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            StringAssert.Contains(payload.RootElement.GetProperty("text").GetProperty("content").GetString(), "测试客服组");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(accepted ? "{\"errcode\":0}" : "{\"errcode\":40014}") };
        }));
        var adapter = new NotificationHttpAdapter(http, Options.Create(new NotificationOptions { Enabled = true }),
            scope.ServiceProvider.GetRequiredService<IConfigurationRepository>(), scope.ServiceProvider.GetRequiredService<IReceptionRepository>());
        await Assert.ThrowsExactlyAsync<NotificationDeliveryException>(() => adapter.SendAsync(task, default));
        accepted = true;
        await adapter.SendAsync(task, default);
        var settings = await db.Set<ChatNotificationConfiguration>().SingleAsync();
        settings.GroupHooks[TestGroupId] = new("next-hook-123", settings.GroupHooks[TestGroupId].Version + 1);
        await db.SaveChangesAsync();
        var changed = await Assert.ThrowsExactlyAsync<NotificationDeliveryException>(() => adapter.SendAsync(task, default));
        Assert.AreEqual("GROUP_HOOK_CHANGED", changed.Code);
        Assert.AreEqual(2, sent);
    }

    private sealed class ChatHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        /// <summary>
        /// 将机器人请求交给当前测试提供的可控接收端。
        /// </summary>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request);
    }
}
