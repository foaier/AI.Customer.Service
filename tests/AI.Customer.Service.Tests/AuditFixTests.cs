using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using AI.Customer.Service.Api.Contracts;
using AI.Customer.Service.Common;
using AI.Customer.Service.Domain.Models;
using AI.Customer.Service.Infrastructure.Persistence;
using AI.Customer.Service.Service;
using AI.Customer.Service.Web.Realtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static AI.Customer.Service.Tests.TestApplication;
using AuthenticationOptions = AI.Customer.Service.Web.Security.AuthenticationOptions;

namespace AI.Customer.Service.Tests;

public sealed partial class WorkflowTests
{
    /// <summary>
    /// 普通有效账号和普通客服均不能管理配置或导出会话，空白名单也不隐式开放权限。
    /// </summary>
    [TestMethod]
    public async Task ManagementRequiresExplicitAllowlist()
    {
        await application.ConfigureAsync();
        using var manager = application.Client("agent-a");
        var config = await GetAsync(manager, "/api/customer-service/configuration");
        foreach (var account in new[] { "visitor", "agent-b" })
        {
            using var client = application.Client(account);
            await GetAsync(client, "/api/customer-service/configuration", HttpStatusCode.Forbidden);
            await SendAsync(client, HttpMethod.Put, "/api/customer-service/configuration", config, HttpStatusCode.Forbidden);
            await GetAsync(client, "/api/customer-service/exports/conversations?assistantConfigId=assistant-a", HttpStatusCode.Forbidden);
        }
        application.Services.GetRequiredService<IOptions<AuthenticationOptions>>().Value.ManagerAccountIds = [];
        await GetAsync(manager, "/api/customer-service/configuration", HttpStatusCode.Forbidden);
    }

    /// <summary>
    /// 配置保存等待外部账号验证期间新认领接待，事务内复核必须拒绝移除认领者。
    /// </summary>
    [TestMethod]
    public async Task MemberRemovalRechecksClaimsInsideTransaction()
    {
        await application.ConfigureAsync();
        using var visitor = application.Client();
        using var agent = application.Client("agent-a");
        var id = await SessionAsync(visitor);
        var episode = await RequestAsync(visitor, id);
        var config = (await GetAsync(agent, "/api/customer-service/configuration")).Deserialize<RoutingCommand>(JsonDefaults.Options)!;
        var draft = config with { Groups = config.Groups.Select(group => group with { Members = group.Members.Where(member => member.AccountId != "agent-a").ToList() }).ToList() };
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        application.DirectoryPort.BeforeRequire = async (account, ct) =>
        {
            if (account != "agent-b") return;
            entered.TrySetResult();
            await release.Task.WaitAsync(ct);
        };
        var save = agent.PutAsJsonAsync("/api/customer-service/configuration", draft);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await SendAsync(agent, HttpMethod.Post, AgentPath(id) + "/claim", new { requestId = "concurrent-claim", expectedVersion = episode.GetProperty("version").GetInt64() });
        }
        finally { release.TrySetResult(); }
        using var response = await save;
        Assert.AreEqual(HttpStatusCode.Conflict, response.StatusCode);
        await GetAsync(agent, AgentPath(id) + "/reception");
    }

    /// <summary>
    /// 已认领但尚未结案的邮件工单也阻止移除客服，避免取消在线接待后丢失处理人。
    /// </summary>
    [TestMethod]
    public async Task MemberRemovalPreservesAssignedFollowups()
    {
        await application.ConfigureAsync();
        using var visitor = application.Client();
        using var agent = application.Client("agent-a");
        var id = await SessionAsync(visitor);
        var episode = (await RequestAsync(visitor, id)).GetProperty("episodeId").GetString();
        var waiting = await GetAsync(visitor, VisitorPath(id) + "/waiting");
        await SendAsync(visitor, HttpMethod.Post, VisitorPath(id) + "/waiting", new { expectedVersion = waiting.GetProperty("version").GetInt64(), action = "EMAIL", email = "visitor@example.com" });
        await SendAsync(agent, HttpMethod.Post, AgentPath(id) + "/followups/" + episode + "/claim", new { requestId = "claim-email", expectedVersion = 1 });
        var config = (await GetAsync(agent, "/api/customer-service/configuration")).Deserialize<RoutingCommand>(JsonDefaults.Options)!;
        var draft = config with { Groups = config.Groups.Select(group => group with { Members = group.Members.Where(member => member.AccountId != "agent-a").ToList() }).ToList() };
        await SendAsync(agent, HttpMethod.Put, "/api/customer-service/configuration", draft, HttpStatusCode.Conflict);
        await GetAsync(agent, AgentPath(id) + "/followups/" + episode + "/form");
    }

    /// <summary>
    /// 多于一百条不可见旧工单不能挡住后续待办，可见工单按稳定顺序连续分页。
    /// </summary>
    [TestMethod]
    public async Task FollowupFiltersRunBeforePaging()
    {
        await application.ConfigureAsync();
        using var visitor = application.Client();
        using var agent = application.Client("agent-a");
        var id = await SessionAsync(visitor);
        await using (var scope = application.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CustomerServiceDbContext>();
            for (var index = 0; index < 203; index++)
            {
                var episode = "page-episode-" + index;
                db.Add(new Followup
                {
                    Id = "form-" + index,
                    ConversationId = id,
                    AssistantConfigId = "assistant-a",
                    PrincipalId = "visitor",
                    EpisodeId = episode,
                    TicketId = "ticket-" + index,
                    GroupId = "group_test_support",
                    RequestId = "request-" + index,
                    Content = "分页测试留言",
                    ContactName = "访客" + index,
                    State = index < 200 ? "CLAIMED" : "OPEN",
                    AssignedTo = index < 100 ? "agent-b" : index < 200 ? "agent-a" : null,
                    SubmittedAt = application.Clock.GetLocalNow().LocalDateTime.AddSeconds(index)
                });
                if (index >= 200)
                {
                    db.Add(new Episode { Id = episode, ConversationId = id, AssistantConfigId = "assistant-a", PrincipalId = "visitor", GroupId = "group_test_support" });
                    db.Add(new Waiting
                    {
                        Id = "waiting-" + index,
                        ConversationId = id,
                        AssistantConfigId = "assistant-a",
                        PrincipalId = "visitor",
                        EpisodeId = episode,
                        Email = "visitor" + index + "@example.com"
                    });
                }
                if (index is >= 100 and < 200) db.Add(new FollowupResponse
                {
                    Id = "response-" + index,
                    ConversationId = id,
                    AssistantConfigId = "assistant-a",
                    PrincipalId = "visitor",
                    EpisodeId = episode,
                    TicketId = "ticket-" + index,
                    ActorId = "agent-a",
                    Subject = "已处理",
                    Content = "处理结果",
                    State = DeliveryState.CLOSED
                });
            }
            await db.SaveChangesAsync();
        }
        var first = await GetAsync(agent, "/api/customer-service/agents/followups?assistantConfigId=assistant-a&size=2");
        Assert.AreEqual(2, first.GetProperty("followups").GetArrayLength());
        Assert.AreEqual("ticket-200", first.GetProperty("followups")[0].GetProperty("ticketId").GetString());
        Assert.AreEqual("visitor200@example.com", first.GetProperty("followups")[0].GetProperty("contactEmail").GetString());
        Assert.IsTrue(first.GetProperty("hasMore").GetBoolean());
        var second = await GetAsync(agent, "/api/customer-service/agents/followups?assistantConfigId=assistant-a&size=2&page=2");
        Assert.AreEqual("ticket-202", second.GetProperty("followups")[0].GetProperty("ticketId").GetString());
        Assert.IsFalse(second.GetProperty("hasMore").GetBoolean());
        var summary = await GetAsync(agent, "/api/customer-service/agents/inbox/summary?assistantConfigId=assistant-a");
        Assert.AreEqual(3, summary.GetProperty("newFollowupCount").GetInt32());
    }

    /// <summary>
    /// 排除词同时约束模型候选与默认降级；模型给出被排除的组时不能接受该结果。
    /// </summary>
    [TestMethod]
    public async Task ExclusionsApplyToModelAndFallback()
    {
        var excluded = new ReceptionGroup("sales", "销售", "", true, "ANY", [], ["招聘"], "", [new("agent-a", "甲")]);
        var allowed = excluded with { Id = "hr", Name = "人事", ExcludedKeywords = [] };
        var config = new RoutingConfiguration { Groups = [excluded, allowed], Routes = [new("assistant-a", ["sales", "hr"], "sales")] };
        var router = new GroupRoutingService(application.Model);
        application.Model.ClassificationResult = new("sales", 1, "MODEL");
        await Assert.ThrowsExactlyAsync<BusinessException>(() => router.ResolveAsync(config, new("conversation", "assistant-a"), "招聘", default));
        CollectionAssert.AreEqual(new[] { "hr" }, application.Model.CandidateIds);
        application.Model.ClassificationResult = new("hr", 1, "MODEL");
        Assert.AreEqual("hr", (await router.ResolveAsync(config, new("conversation", "assistant-a"), "招聘", default)).Group.Id);
        config.Groups = [excluded, allowed with { ExcludedKeywords = ["招聘"] }];
        var calls = application.Model.ClassificationCalls;
        await Assert.ThrowsExactlyAsync<BusinessException>(() => router.ResolveAsync(config, new("conversation", "assistant-a"), "招聘", default));
        Assert.AreEqual(calls, application.Model.ClassificationCalls);
    }

    /// <summary>
    /// 用户中心故障暂停投递但保留连接，持续故障会续租，恢复后解除暂停并继续权限复核。
    /// </summary>
    [TestMethod]
    public async Task RealtimeSubscriptionsRecoverAfterDirectoryOutage()
    {
        await application.ConfigureAsync();
        var registry = application.Services.GetRequiredService<IRealtimeSubscriptionRegistry>();
        var instance = application.Services.GetRequiredService<RealtimeInstanceIdentity>();
        var monitor = application.Services.GetRequiredService<RealtimeConnectionMonitorWorker>();
        var now = application.Clock.GetUtcNow();
        await registry.AddAsync(new("outage", "agent", instance.Value, "agent-a", "assistant-a", null, false, now, now.AddSeconds(90)), default);
        application.DirectoryPort.Unavailable = true;
        application.Clock.Advance(TimeSpan.FromSeconds(61));
        await monitor.RunOnceAsync(default);
        Assert.IsTrue((await registry.FindAsync("outage", default))!.Suspended);
        application.Clock.Advance(TimeSpan.FromSeconds(61));
        await monitor.RunOnceAsync(default);
        Assert.IsTrue((await registry.FindAsync("outage", default))!.Suspended);
        application.DirectoryPort.Unavailable = false;
        await monitor.RunOnceAsync(default);
        Assert.IsFalse((await registry.FindAsync("outage", default))!.Suspended);
        application.DirectoryPort.Disabled.Add("agent-a");
        application.Clock.Advance(TimeSpan.FromSeconds(61));
        await monitor.RunOnceAsync(default);
        Assert.IsNull(await registry.FindAsync("outage", default));
    }

    /// <summary>
    /// 访客协商与实际 WebSocket 建连复用同一票据，握手后确实收到授权刷新事件。
    /// </summary>
    [TestMethod]
    public async Task VisitorNegotiationAndTransportDeliverRealtimeEvents()
    {
        using var visitor = application.Client();
        var id = await SessionAsync(visitor);
        var ticket = (await SendAsync(visitor, HttpMethod.Post, "/api/customer-service/realtime/visitor-ticket", new { conversationId = id })).GetProperty("token").GetString()!;
        using var negotiate = await visitor.PostAsync("/hubs/visitor/negotiate?negotiateVersion=1&access_token=" + Uri.EscapeDataString(ticket), new StringContent(""));
        negotiate.EnsureSuccessStatusCode();
        var negotiation = await negotiate.Content.ReadFromJsonAsync<JsonElement>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var sockets = application.Server.CreateWebSocketClient();
        using var socket = await sockets.ConnectAsync(new Uri("ws://localhost/hubs/visitor?id=" + Uri.EscapeDataString(negotiation.GetProperty("connectionToken").GetString()!) + "&access_token=" + Uri.EscapeDataString(ticket)), timeout.Token);
        await socket.SendAsync(Encoding.UTF8.GetBytes("{\"protocol\":\"json\",\"version\":1}\u001e"), WebSocketMessageType.Text, true, timeout.Token);
        var buffer = new byte[4096];
        var handshake = await socket.ReceiveAsync(buffer.AsMemory(), timeout.Token);
        StringAssert.Contains(Encoding.UTF8.GetString(buffer, 0, handshake.Count), "{}\u001e");
        var registry = application.Services.GetRequiredService<IRealtimeSubscriptionRegistry>();
        while ((await registry.VisitorsAsync(id, timeout.Token)).Count == 0)
            await Task.Delay(10, timeout.Token);
        await using var scope = application.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<RealtimeSignalRDispatcher>().DispatchAsync(new("test-delivery", "conversation.changed", id, "assistant-a", DateTime.Now), timeout.Token);
        var notification = await socket.ReceiveAsync(buffer.AsMemory(), timeout.Token);
        StringAssert.Contains(Encoding.UTF8.GetString(buffer, 0, notification.Count), "ConversationChanged");
        socket.Abort();
    }

    /// <summary>
    /// 同账号的多个连接只校验一次，不同账号能并行复核且暂停连接不参与投递。
    /// </summary>
    [TestMethod]
    public async Task RealtimeDispatchDeduplicatesAccountsAndValidatesConcurrently()
    {
        await application.ConfigureAsync();
        var registry = application.Services.GetRequiredService<IRealtimeSubscriptionRegistry>();
        var now = application.Clock.GetUtcNow();
        foreach (var account in new[] { "agent-a", "agent-b" })
            for (var index = 0; index < 3; index++)
                await registry.AddAsync(new(account + index, "agent", "test-instance", account, "assistant-a", null, false, now, now.AddSeconds(90)), default);
        await registry.AddAsync(new("suspended", "agent", "test-instance", "visitor", "assistant-a", null, false, now, now.AddSeconds(90), true), default);
        application.DirectoryPort.Calls.Clear();
        var bothEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = 0;
        application.DirectoryPort.BeforeRequire = async (_, ct) =>
        {
            if (Interlocked.Increment(ref entered) == 2) bothEntered.TrySetResult();
            await bothEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        };
        await using var scope = application.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<RealtimeSignalRDispatcher>().DispatchAsync(new("parallel", "inbox.changed", null, "assistant-a", DateTime.Now), default);
        Assert.AreEqual(1, application.DirectoryPort.Calls["agent-a"]);
        Assert.AreEqual(1, application.DirectoryPort.Calls["agent-b"]);
        Assert.IsFalse(application.DirectoryPort.Calls.ContainsKey("visitor"));
    }
}
