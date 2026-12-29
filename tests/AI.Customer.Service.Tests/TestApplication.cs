using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using AI.Customer.Service.Common;
using AI.Customer.Service.Domain.Models;
using AI.Customer.Service.Domain.Ports;
using AI.Customer.Service.Infrastructure.Configuration;
using AI.Customer.Service.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AI.Customer.Service.Tests;

/// <summary>
/// 真实 MVC、JWT、SQLite 事务和 SignalR 的隔离宿主，外部账号、模型和网关明确替身。
/// </summary>
public sealed class TestApplication : WebApplicationFactory<Program>
{
    /// <summary>
    /// 测试专用临时数据库目录，绝不使用应用默认数据库。
    /// </summary>
    private readonly string directory;
    private readonly bool removeDirectoryOnDispose;
    /// <summary>
    /// 只供测试签发和验证的密钥，不进入运行配置。
    /// </summary>
    private const string SigningKey = "tests-only-012345678901234567890123456789";
    /// <summary>
    /// 只供访客 Hub 票据测试签名的隔离密钥。
    /// </summary>
    public const string VisitorTicketSigningKey = "tests-only-visitor-ticket-012345678901234567";
    /// <summary>
    /// 可控时钟从营业时间开始，不修改系统时钟。
    /// </summary>
    public TestClock Clock { get; } = new();
    /// <summary>
    /// 明确的模型替身，用于真实 SSE 管线及围栏测试。
    /// </summary>
    public TestModel Model { get; } = new();
    /// <summary>
    /// 框架端到端场景可注入真实 MAF 端口，仅替代外部 HTTP 传输；缺省使用可控模型替身。
    /// </summary>
    public IChatModel? ModelPort { get; init; }
    /// <summary>
    /// 可模拟账号禁用的外部用户中心替身。
    /// </summary>
    public TestDirectory DirectoryPort { get; } = new();
    /// <summary>
    /// 可模拟拒绝和受理的通知网关替身。
    /// </summary>
    public TestNotification Notification { get; } = new();
    /// <summary>
    /// 记录实时 Outbox 发布尝试并可控模拟 RabbitMQ 暂时不可用。
    /// </summary>
    public TestRealtimePublisher RealtimePublisher { get; } = new();
    /// <summary>
    /// 隔离场景可配置新会话外部身份门禁。
    /// </summary>
    public bool ExternalIdentityRequired { get; init; }
    /// <summary>
    /// 控制测试宿主是否创建独立 Quartz Scheduler Owner 和 SQLite JobStore。
    /// </summary>
    public bool QuartzOwnerEnabled { get; init; }
    /// <summary>
    /// 控制测试宿主是否映射仅供开发环境使用的本地登录端点。
    /// </summary>
    public bool LocalAuthenticationEnabled { get; init; }
    /// <summary>
    /// 可替换测试专用访客票据签名密钥，用空值模拟缺失部署配置。
    /// </summary>
    public string? VisitorTicketSigningKeyOverride { get; init; }

    /// <summary>
    /// 创建使用独立临时目录的测试宿主。
    /// </summary>
    public TestApplication() : this(null, true)
    {
    }

    /// <summary>
    /// 创建可复用指定隔离目录的测试宿主，用于验证进程重启后的调度持久化。
    /// </summary>
    /// <param name="testDirectory">
    /// 可选的测试专用数据库目录。
    /// </param>
    /// <param name="removeDirectoryOnDispose">
    /// 释放宿主后是否删除该测试目录。
    /// </param>
    public TestApplication(string? testDirectory, bool removeDirectoryOnDispose = true)
    {
        directory = testDirectory ?? Path.Combine(Path.GetTempPath(), "ai-customer-service-tests", Guid.NewGuid().ToString("N"));
        this.removeDirectoryOnDispose = removeDirectoryOnDispose;
    }

    /// <summary>
    /// 替换外部依赖和数据源，其余正式应用代码保持真实装配。
    /// </summary>
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Directory.CreateDirectory(directory);
        builder.UseEnvironment("Development");
        builder.UseSetting("Quartz:Owner:Enabled", QuartzOwnerEnabled.ToString());
        builder.UseSetting("Quartz:Owner:DatabasePath", Path.Combine(directory, "quartz.db"));
        builder.UseSetting("LocalAuthentication:Enabled", LocalAuthenticationEnabled.ToString());
        builder.UseSetting("LocalAuthentication:AccountId", "quartz-admin");
        builder.UseSetting("Authentication:Issuer", "tests");
        builder.UseSetting("Authentication:Audience", "tests");
        builder.UseSetting("Authentication:SigningKey", SigningKey);
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Database:ConnectionString"] = "Data Source=" + Path.Combine(directory, "test.db"),
            ["Authentication:Issuer"] = "tests",
            ["Authentication:Audience"] = "tests",
            ["Authentication:ManagerAccountIds:0"] = "agent-a",
            ["Authentication:SigningKey"] = SigningKey,
            ["Realtime:VisitorTicket:SigningKey"] = VisitorTicketSigningKeyOverride ?? VisitorTicketSigningKey,
            ["Quartz:Owner:Enabled"] = QuartzOwnerEnabled.ToString(),
            ["Quartz:Owner:DatabasePath"] = Path.Combine(directory, "quartz.db"),
            ["Quartz:Dashboard:AllowedAccountIds:0"] = "quartz-admin",
            ["LocalAuthentication:Enabled"] = LocalAuthenticationEnabled.ToString(),
            ["LocalAuthentication:AccountId"] = "quartz-admin",
            ["Assistants:Items:0:Id"] = "assistant-a",
            ["Assistants:Items:0:Name"] = "测试助手",
            ["Assistants:Items:0:AllowAnonymous"] = "true",
            ["Assistants:Items:0:ExternalIdentityRequired"] = ExternalIdentityRequired.ToString(),
            ["CustomerService:Capacity"] = "1"
        }));
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<CustomerServiceDbContext>>();
            services.AddDbContext<CustomerServiceDbContext>(options => options.UseSqlite("Data Source=" + Path.Combine(directory, "test.db") + ";Default Timeout=5"));
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
            services.RemoveAll<IAccountDirectory>();
            services.AddSingleton<IAccountDirectory>(DirectoryPort);
            services.RemoveAll<IChatModel>();
            services.AddSingleton<IChatModel>(ModelPort ?? Model);
            services.RemoveAll<INotificationPort>();
            services.AddSingleton<INotificationPort>(Notification);
            services.RemoveAll<IRealtimeEventPublisher>();
            services.AddSingleton<IRealtimeEventPublisher>(RealtimePublisher);
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.Authority = null;
                options.ConfigurationManager = null;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = "tests",
                    ValidateAudience = true,
                    ValidAudience = "tests",
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.Zero,
                    RequireExpirationTime = true,
                    RequireSignedTokens = true,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey))
                };
            });
        });
    }

    /// <summary>
    /// 创建携带正式签名 JWT 的 HTTP 客户端，账号不会从测试身份头注入。
    /// </summary>
    public HttpClient Client(string account = "visitor")
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(account));
        return client;
    }

    /// <summary>
    /// 按正式规则生成测试 JWT，支持租户和过期验证。
    /// </summary>
    public static string Token(string account, bool expired = false) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "tests",
            Audience = "tests",
            IssuedAt = DateTime.Now.AddMinutes(-2),
            NotBefore = DateTime.Now.AddMinutes(-2),
            Expires = DateTime.Now.AddMinutes(expired ? -1 : 10),
            Subject = new ClaimsIdentity([new Claim("accountId", account)]),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey)), SecurityAlgorithms.HmacSha256)
        });

    /// <summary>
    /// 生成限定单会话和访客 Hub audience 的测试凭据，可显式构造过期凭据。
    /// </summary>
    public static string VisitorTicket(string account, string conversationId, string assistantConfigId, bool expired = false, bool guest = false) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "AI.Customer.Service",
            Audience = "AI.Customer.Service.VisitorHub",
            IssuedAt = DateTime.Now.AddMinutes(-2),
            NotBefore = DateTime.Now.AddMinutes(-2),
            Expires = DateTime.Now.AddMinutes(expired ? -1 : 2),
            Subject = new ClaimsIdentity([
                new Claim("accountId", account),
                new Claim("conversation_id", conversationId),
                new Claim("assistant_config_id", assistantConfigId),
                new Claim("realtime_guest", guest ? "true" : "false")
            ]),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(VisitorTicketSigningKey)), SecurityAlgorithms.HmacSha256)
        });

    /// <summary>
    /// 保存动态测试客服组并关联两个正式账号替身，未上线仍具备手动接单资格。
    /// </summary>
    public async Task ConfigureAsync()
    {
        using var manager = Client("agent-a");
        var current = await GetAsync(manager, "/api/customer-service/configuration");
        var members = new List<Member> { new("agent-a", "客户端名不授予权限"), new("agent-b", "客服乙") };
        var groups = new List<ReceptionGroup>
        {
            new("group_test_support", "测试客服组", "处理测试客服和账单会话", true, "ANY", ["账单"], [], "处理测试客服和账单问题。", members)
        };
        await SendAsync(manager, HttpMethod.Put, "/api/customer-service/configuration", new
        {
            version = current.GetProperty("version").GetInt64(),
            groups,
            routes = new[] { new { assistantConfigId = "assistant-a", groupIds = new[] { "group_test_support" }, defaultGroupId = "group_test_support" } }
        });
    }

    /// <summary>
    /// 通过真实会话 HTTP 入口创建共享 conversation。
    /// </summary>
    public static async Task<string> SessionAsync(HttpClient visitor)
    {
        using var response = await visitor.GetAsync("/api/agent/sessionId?assistantConfigId=assistant-a");
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        return json.GetProperty("returnObj").GetProperty("sessionId").GetString()!;
    }

    /// <summary>
    /// 发送严格 JSON 命令并校验业务响应状态，失败输出只供测试诊断。
    /// </summary>
    public static async Task<JsonElement> SendAsync(HttpClient client, HttpMethod method, string path, object input, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(input, options: JsonDefaults.Options) };
        using var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();
        Assert.AreEqual(expected, response.StatusCode, content);
        using var json = JsonDocument.Parse(content);
        return json.RootElement.TryGetProperty("data", out var data) ? data.Clone() : json.RootElement.Clone();
    }

    /// <summary>
    /// 读取真实 HTTP 安全业务投影。
    /// </summary>
    public static async Task<JsonElement> GetAsync(HttpClient client, string path, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var response = await client.GetAsync(path);
        var content = await response.Content.ReadAsStringAsync();
        Assert.AreEqual(expected, response.StatusCode, content);
        using var json = JsonDocument.Parse(content);
        return json.RootElement.TryGetProperty("data", out var data) ? data.Clone() : json.RootElement.Clone();
    }

    /// <summary>
    /// 测试后只删除已校验的本测试临时目录，不访问工作区数据。
    /// </summary>
    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteClearPools();
        var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "ai-customer-service-tests")) + Path.DirectorySeparatorChar;
        if (removeDirectoryOnDispose && Path.GetFullPath(directory).StartsWith(root, StringComparison.OrdinalIgnoreCase) && Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>
    /// 关闭测试 SQLite 连接池以释放 Windows 文件句柄。
    /// </summary>
    private static void SqliteClearPools() => SqliteConnection.ClearAllPools();
}

/// <summary>
/// 验证 Outbox Relay 行为的可控发布端替身。
/// </summary>
public sealed class TestRealtimePublisher : IRealtimeEventPublisher
{
    private int failuresRemaining;

    /// <summary>
    /// 设置后续发布需要失败的次数，用于验证可靠重试。
    /// </summary>
    public int FailuresRemaining
    {
        get => Volatile.Read(ref failuresRemaining);
        set => Volatile.Write(ref failuresRemaining, Math.Max(0, value));
    }

    /// <summary>
    /// 返回已成功发布的刷新事件快照。
    /// </summary>
    public ConcurrentQueue<RealtimeEvent> Published { get; } = new();

    /// <summary>
    /// 模拟 publisher confirm 前失败，或记录已确认发布的事件。
    /// </summary>
    /// <param name="value">
    /// 事务性 Outbox 转换得到的实时刷新事件。
    /// </param>
    /// <param name="ct">
    /// 当前发布尝试的取消令牌。
    /// </param>
    public Task PublishAsync(RealtimeEvent value, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        while (true)
        {
            var remaining = Volatile.Read(ref failuresRemaining);
            if (remaining <= 0) break;
            if (Interlocked.CompareExchange(ref failuresRemaining, remaining - 1, remaining) == remaining)
                throw new HttpRequestException("测试发布端暂不可用");
        }
        Published.Enqueue(value);
        return Task.CompletedTask;
    }
}

/// <summary>
/// 可推进的业务时钟，仅影响领域期限，不改变 JWT 的系统时钟。
/// </summary>
public sealed class TestClock : TimeProvider
{
    /// <summary>
    /// 初始为周一中国标准时间十一点，满足缺省营业区间。
    /// </summary>
    private DateTimeOffset now = DateTimeOffset.Parse("2026-11-09T11:00:00+08:00");
    /// <summary>
    /// 提供时钟基准瞬间，业务调用 GetLocalNow 获取服务器本地时间。
    /// </summary>
    public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    /// <summary>
    /// 推进业务期限以测试五分钟、十分钟及租约恢复。
    /// </summary>
    public void Advance(TimeSpan interval) => now += interval;
}

/// <summary>
/// 外部账号系统替身，不注册任何本地生产测试后门。
/// </summary>
public sealed class TestDirectory : IAccountDirectory
{
    /// <summary>
    /// 在账号查询前暂停或记录调用，用于确定性重现保存配置与认领之间的并发。
    /// </summary>
    public Func<string, CancellationToken, Task>? BeforeRequire { get; set; }
    /// <summary>
    /// 模拟用户中心暂时不可用，权限复核应暂停并允许恢复。
    /// </summary>
    public bool Unavailable { get; set; }
    /// <summary>
    /// 记录每个账号的校验次数，用于验证同一事件多连接去重。
    /// </summary>
    public ConcurrentDictionary<string, int> Calls { get; } = new();
    /// <summary>
    /// 模拟外部账号禁用名单。
    /// </summary>
    public HashSet<string> Disabled { get; } = [];
    /// <summary>
    /// 仅允许固定测试租户组织中未被禁用的预设账号，并返回测试用权威名称。
    /// </summary>
    public async Task<Member> RequireAsync(string account, CancellationToken ct)
    {
        Calls.AddOrUpdate(account, 1, (_, count) => count + 1);
        if (BeforeRequire is not null) await BeforeRequire(account, ct);
        if (Unavailable) throw BusinessException.Unavailable("测试用户中心暂不可用");
        return !Disabled.Contains(account) && account is "agent-a" or "agent-b" or "visitor"
            ? new Member(account, "权威名称-" + account)
            : throw BusinessException.Forbidden("外部账号未启用");
    }
    /// <summary>
    /// 返回固定的单页测试人员组，用于隔离真实用户中心依赖。
    /// </summary>
    public Task<DirectoryPage<DirectoryGroup>> GroupsAsync(string? keyword, string? cursor, int limit, CancellationToken ct) =>
        Task.FromResult(new DirectoryPage<DirectoryGroup>("READY", [new("external-group", "用户中心组")], null, false));
    /// <summary>
    /// 返回固定的两位测试客服候选，供目录及路由回归使用。
    /// </summary>
    public Task<DirectoryPage<Member>> AccountsAsync(string group, string? keyword, string? cursor, int limit, CancellationToken ct) =>
        Task.FromResult(new DirectoryPage<Member>("READY", [new("agent-a", "客服甲"), new("agent-b", "客服乙")], null, false));
}

/// <summary>
/// 明确的流式模型替身，可控制并发轮次暂停和最终失败。
/// </summary>
public sealed class TestModel : IChatModel
{
    /// <summary>
    /// 记录实际送入模型的候选组，验证排除词不能被模型结果绕过。
    /// </summary>
    public string[] CandidateIds { get; private set; } = [];
    /// <summary>
    /// 返回指定分类结果，默认模拟低置信降级。
    /// </summary>
    public Classification ClassificationResult { get; set; } = new(null, 0, "TEST_FALLBACK");
    /// <summary>
    /// 记录语义分类调用次数，验证明确关键词优先和低置信默认组降级。
    /// </summary>
    public int ClassificationCalls { get; private set; }
    /// <summary>
    /// 模拟生成失败，禁止被视作真实模型验收。
    /// </summary>
    public bool Fail { get; set; }
    /// <summary>
    /// 可控回复正文。
    /// </summary>
    public string Reply { get; set; } = "请在展馆服务台办理。还有其他问题需要帮助吗？";
    /// <summary>
    /// 可控受限工具结果。
    /// </summary>
    public ModelDelta? Tool { get; set; }
    /// <summary>
    /// 按测试配置抛出生成失败，或依次返回预设文本和可选工具候选。
    /// </summary>
    public async IAsyncEnumerable<ModelDelta> StreamAsync(ModelRequest request, [EnumeratorCancellation] CancellationToken ct)
    {
        await Task.Yield();
        if (Fail)
        {
            throw BusinessException.Unavailable("测试模型不可用");
        }
        yield return new(Reply);
        if (Tool is not null)
        {
            yield return Tool;
        }
    }
    /// <summary>
    /// 固定返回低置信无目标组候选，用于确定性验证默认组降级。
    /// </summary>
    public Task<Classification> ClassifyAsync(Scope scope, string context, IReadOnlyList<ReceptionGroup> groups, CancellationToken ct)
    {
        ClassificationCalls++;
        CandidateIds = groups.Select(group => group.Id).ToArray();
        return Task.FromResult(ClassificationResult);
    }
}

/// <summary>
/// 可靠网关替身，记录受理键用于验证 Worker 幂等和重试。
/// </summary>
public sealed class TestNotification : INotificationPort
{
    /// <summary>
    /// 模拟部署级消息推送开关，供任务登记和领取的关闭场景使用。
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// 模拟网关拒绝，任务应退避且最终 DEAD。
    /// </summary>
    public bool Reject { get; set; }
    /// <summary>
    /// 测试真实仓储的持久开关过滤。
    /// </summary>
    public bool UsePersistedNotificationConfiguration { get; set; }
    /// <summary>
    /// 模拟供应商明确的可重试或永久失败。
    /// </summary>
    public NotificationDeliveryException? Failure { get; set; }
    /// <summary>
    /// 按稳定事件键记录受理事实。
    /// </summary>
    public HashSet<string> Accepted { get; } = [];
    /// <summary>
    /// 配置测试网关支持的任务类型，默认支持邮件通知、邮件回复和内部通知。
    /// </summary>
    public IReadOnlyCollection<string> SupportedKinds { get; set; } = ["EMAIL", "EMAIL_REPLY", "INTERNAL"];
    /// <summary>
    /// 按测试配置模拟供应商失败或拒绝，否则按稳定事件键记录受理事实。
    /// </summary>
    public Task SendAsync(ReliableTask task, CancellationToken ct)
    {
        if (Failure is not null) throw Failure;
        if (Reject)
        {
            throw BusinessException.Unavailable("测试网关拒绝");
        }
        Accepted.Add(task.EventKey);
        return Task.CompletedTask;
    }
}
