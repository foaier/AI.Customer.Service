using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using AI.Customer.Service.Api.Contracts;
using AI.Customer.Service.Common;
using AI.Customer.Service.Domain.Models;
using AI.Customer.Service.Infrastructure.Persistence;
using AI.Customer.Service.Web.Realtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static AI.Customer.Service.Tests.TestApplication;

namespace AI.Customer.Service.Tests;

public sealed partial class WorkflowTests
{
    /// <summary>
    /// 保存和草稿预览拒绝相同的空成员、重复账号及归一化后重复的关键词，且失败不更改版本。
    /// </summary>
    [TestMethod]
    public async Task RoutingDraftValidationMatchesSave()
    {
        await application.ConfigureAsync();
        using var agent = application.Client("agent-a");
        var config = await GetAsync(agent, "/api/customer-service/configuration");
        foreach (var invalid in new[] { "null-member", "duplicate-member", "duplicate-keyword", "null-route" })
        {
            var draft = JsonNode.Parse(config.GetRawText())!;
            var group = draft["groups"]![0]!;
            switch (invalid)
            {
                case "null-member": group["members"] = new JsonArray((JsonNode?)null); break;
                case "duplicate-member": group["members"]!.AsArray().Add(group["members"]![0]!.DeepClone()); break;
                case "duplicate-keyword": group["matchKeywords"] = new JsonArray("退款", " 退款 "); break;
                case "null-route": draft["routes"]![0] = null; break;
            }
            await SendAsync(agent, HttpMethod.Put, "/api/customer-service/configuration", draft, HttpStatusCode.BadRequest);
            await SendAsync(agent, HttpMethod.Post, "/api/customer-service/configuration/preview", new JsonObject
            {
                ["assistantConfigId"] = "assistant-a",
                ["context"] = "咨询退款",
                ["groups"] = draft["groups"]!.DeepClone(),
                ["route"] = draft["routes"]![0]?.DeepClone()
            }, HttpStatusCode.BadRequest);
        }
        var unchanged = await GetAsync(agent, "/api/customer-service/configuration");
        Assert.AreEqual(config.GetProperty("version").GetInt64(), unchanged.GetProperty("version").GetInt64());
        Assert.AreEqual(0, application.Model.ClassificationCalls);
    }

    /// <summary>
    /// 原人工申请的重放不重新路由，停用助手接待后仍返回原回执，而新的申请继续拒绝。
    /// </summary>
    [TestMethod]
    public async Task HandoffReplayDoesNotDependOnCurrentRouting()
    {
        await application.ConfigureAsync();
        using var visitor = application.Client();
        using var agent = application.Client("agent-a");
        var id = await SessionAsync(visitor);
        var original = await RequestAsync(visitor, id, "original-request");
        var config = (await GetAsync(agent, "/api/customer-service/configuration")).Deserialize<RoutingCommand>(JsonDefaults.Options)!;
        await SendAsync(agent, HttpMethod.Put, "/api/customer-service/configuration", config with { Routes = [] });
        var calls = application.Model.ClassificationCalls;
        var replay = await RequestAsync(visitor, id, "original-request");
        Assert.IsTrue(replay.GetProperty("replayed").GetBoolean());
        Assert.AreEqual(original.GetProperty("episodeId").GetString(), replay.GetProperty("episodeId").GetString());
        Assert.AreEqual(calls, application.Model.ClassificationCalls);
        await SendAsync(visitor, HttpMethod.Post, VisitorPath(id) + "/handoffs",
            new { requestId = "new-request", email = "visitor@example.com" }, HttpStatusCode.Conflict);
    }

    /// <summary>
    /// 访客拒绝建议只保存决定，即使未配置客服路由也不访问模型或创建人工周期。
    /// </summary>
    [TestMethod]
    public async Task DismissProposalDoesNotRequireRouting()
    {
        using var visitor = application.Client();
        var id = await SessionAsync(visitor);
        await using (var scope = application.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CustomerServiceDbContext>();
            db.Add(new Proposal
            {
                Id = "proposal-dismiss",
                ConversationId = id,
                AssistantConfigId = "assistant-a",
                PrincipalId = "visitor",
                Epoch = 1,
                CreatedAt = application.Clock.GetLocalNow().LocalDateTime,
                ExpiresAt = application.Clock.GetLocalNow().LocalDateTime.AddMinutes(5)
            });
            await db.SaveChangesAsync();
        }
        var result = await SendAsync(visitor, HttpMethod.Post, VisitorPath(id) + "/handoff-proposals/proposal-dismiss/decision",
            new { requestId = "dismiss", expectedProposalVersion = 1, decision = "DISMISS" });
        Assert.AreEqual("DISMISSED", result.GetProperty("status").GetString());
        Assert.AreEqual(0, application.Model.ClassificationCalls);
        var latest = await GetAsync(visitor, VisitorPath(id) + "/handoffs/latest");
        Assert.AreEqual(JsonValueKind.Null, latest.GetProperty("episode").ValueKind);
    }

    /// <summary>
    /// 连接复核与断开交错时，迟到的续租不能重新建立已删除的订阅。
    /// </summary>
    [TestMethod]
    public async Task RefreshDoesNotRecreateRemovedSubscription()
    {
        var registry = new InMemoryRealtimeSubscriptionRegistry(application.Clock);
        var now = application.Clock.GetUtcNow();
        var connection = new RealtimeConnection("removed", "agent", "instance", "agent-a", "assistant-a", null, false, now, now.AddSeconds(90));
        await registry.AddAsync(connection, default);
        await registry.RemoveAsync(connection.ConnectionId, default);
        await registry.RefreshAsync(connection with { ExpiresAt = now.AddSeconds(180) }, default);
        Assert.IsNull(await registry.FindAsync(connection.ConnectionId, default));
        Assert.AreEqual(0, (await registry.ActiveAsync(default)).Count);
    }

    /// <summary>
    /// 一千条其他组的新通知不能挤掉目标组的投递历史，筛选必须先于数量限制。
    /// </summary>
    [TestMethod]
    public async Task GroupNotificationsFilterBeforeLimit()
    {
        await application.ConfigureAsync();
        using var visitor = application.Client();
        using var agent = application.Client("agent-a");
        var id = await SessionAsync(visitor);
        await using (var scope = application.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CustomerServiceDbContext>();
            foreach (var group in new[] { "group_test_support", "other-group" })
                db.Add(new Episode { Id = "notify-" + group, ConversationId = id, AssistantConfigId = "assistant-a", PrincipalId = "visitor", GroupId = group });
            for (var index = 0; index <= 1000; index++)
            {
                var group = index == 0 ? "group_test_support" : "other-group";
                var created = application.Clock.GetLocalNow().LocalDateTime.AddSeconds(index);
                db.Add(new ReliableTask
                {
                    Id = "notification-" + index,
                    EventKey = "notification-" + index,
                    ConversationId = id,
                    AssistantConfigId = "assistant-a",
                    PrincipalId = "visitor",
                    EpisodeId = "notify-" + group,
                    Kind = "HANDOFF_NOTIFY",
                    CreatedAt = created,
                    Payload = JsonSerializer.Serialize(new HandoffNotificationSnapshot("WECOM_ROBOT", group, group, 1,
                        "https://example.com", created, null, null, null), JsonDefaults.Options)
                });
            }
            await db.SaveChangesAsync();
        }
        var result = await GetAsync(agent, "/api/customer-service/configuration/chat-notifications/deliveries?groupId=group_test_support");
        Assert.AreEqual(1, result.GetProperty("deliveries").GetArrayLength());
        Assert.AreEqual("notification-0", result.GetProperty("deliveries")[0].GetProperty("eventKey").GetString());
    }

    /// <summary>
    /// 系统恢复先筛选死信再限制数量，普通登录访客不能恢复任务，客服可以恢复较早的失败记录。
    /// </summary>
    [TestMethod]
    public async Task SystemRetryRequiresMembershipAndFindsOlderDeadTasks()
    {
        await application.ConfigureAsync();
        using var visitor = application.Client();
        using var agent = application.Client("agent-a");
        var id = await SessionAsync(visitor);
        await using (var scope = application.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CustomerServiceDbContext>();
            for (var index = 0; index <= 1000; index++)
                db.Add(new ReliableTask
                {
                    Id = "system-" + index,
                    EventKey = "system-" + index,
                    ConversationId = id,
                    AssistantConfigId = "assistant-a",
                    PrincipalId = "visitor",
                    Kind = "SYSTEM_HANDOFF",
                    State = index == 0 ? DeliveryState.DEAD : DeliveryState.SENT,
                    CreatedAt = application.Clock.GetLocalNow().LocalDateTime.AddSeconds(index)
                });
            await db.SaveChangesAsync();
        }
        var list = await GetAsync(agent, "/api/customer-service/agents/system-handoffs?assistantConfigId=assistant-a");
        Assert.AreEqual(1, list.GetArrayLength());
        await SendAsync(visitor, HttpMethod.Post, AgentPath(id) + "/system-handoff/retry", new { }, HttpStatusCode.Forbidden);
        var result = await SendAsync(agent, HttpMethod.Post, AgentPath(id) + "/system-handoff/retry", new { });
        Assert.AreEqual("system-0", result.GetProperty("eventKey").GetString());
        Assert.AreEqual("PENDING", result.GetProperty("state").GetString());
    }
}
