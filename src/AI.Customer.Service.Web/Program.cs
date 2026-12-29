using System.Text;
using System.Text.Json.Serialization;
using AI.Customer.Service.Common.Converter;
using AI.Customer.Service.Core;
using AI.Customer.Service.Core.Adapters;
using AI.Customer.Service.Core.Models;
using AI.Customer.Service.Domain.Ports;
using AI.Customer.Service.Infrastructure.Configuration;
using AI.Customer.Service.Infrastructure.Persistence;
using AI.Customer.Service.Service;
using AI.Customer.Service.Service.Configuration;
using AI.Customer.Service.Service.Workers;
using AI.Customer.Service.Web.Middleware;
using AI.Customer.Service.Web.Realtime;
using AI.Customer.Service.Web.Security;
using AI.Customer.Service.Web.Exports;
using AI.Customer.Service.Web.Quartz;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;
using StackExchange.Redis;
using Quartz;
using AuthenticationOptions = AI.Customer.Service.Web.Security.AuthenticationOptions;

// 从构建输出读取同源页面，使本机运行和发布包使用同一套前端资源。
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    WebRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot")
});
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false).AddEnvironmentVariables();
var authentication = builder.Configuration.GetSection("Authentication").Get<AuthenticationOptions>() ?? new();
var realtimeRedis = builder.Configuration.GetSection("Realtime:Redis").Get<RealtimeRedisOptions>() ?? new();
var realtimeBroker = builder.Configuration.GetSection("Realtime:RabbitMq").Get<RealtimeBrokerOptions>() ?? new();
var quartzOwner = builder.Configuration.GetSection("Quartz:Owner").Get<QuartzOwnerOptions>() ?? new();
var localAuthentication = builder.Configuration.GetSection("LocalAuthentication").Get<LocalAuthenticationOptions>() ?? new();
if (!realtimeBroker.Enabled && !builder.Environment.IsDevelopment())
    throw new InvalidOperationException("非 Development 环境必须启用 Realtime:RabbitMq:Enabled，以确保实时 Outbox 能可靠投递");
if (localAuthentication.Enabled && !builder.Environment.IsDevelopment())
    throw new InvalidOperationException("LocalAuthentication:Enabled 只能在 Development 环境启用");
if (localAuthentication.Enabled && (string.IsNullOrWhiteSpace(localAuthentication.AccountId) ||
    string.IsNullOrWhiteSpace(authentication.Issuer) || string.IsNullOrWhiteSpace(authentication.Audience) ||
    Encoding.UTF8.GetByteCount(authentication.SigningKey) < 32))
    throw new InvalidOperationException("本地测试登录必须配置 AccountId、Authentication:Issuer、Authentication:Audience 和至少 32 字节 SigningKey");
if (quartzOwner.HistoryRetentionDays is < 1 or > 3650)
    throw new InvalidOperationException("Quartz:Owner:HistoryRetentionDays 必须为 1 至 3650 天");
builder.Services.Configure<AuthenticationOptions>(builder.Configuration.GetSection("Authentication"));
if (localAuthentication.Enabled)
    builder.Services.AddSingleton<LocalAuthenticationTokenIssuer>();
builder.Services.AddOptions<VisitorRealtimeTicketOptions>()
    .Bind(builder.Configuration.GetSection("Realtime:VisitorTicket"))
    .Validate(options => Encoding.UTF8.GetByteCount(options.SigningKey) >= 32,
        "Realtime:VisitorTicket:SigningKey 必须配置为至少 32 字节的独立密钥")
    .Validate(options => !string.IsNullOrWhiteSpace(options.Issuer) && !string.IsNullOrWhiteSpace(options.Audience),
        "Realtime:VisitorTicket:Issuer 和 Audience 必须配置")
    .Validate(options => options.LifetimeSeconds is >= 30 and <= 300,
        "Realtime:VisitorTicket:LifetimeSeconds 必须为 30 至 300 秒")
    .ValidateOnStart();
builder.Services.Configure<QuartzOwnerOptions>(builder.Configuration.GetSection("Quartz:Owner"));
builder.Services.Configure<QuartzDashboardOptions>(builder.Configuration.GetSection("Quartz:Dashboard"));
builder.Services.AddOptions<RealtimeBrokerOptions>()
    .Validate(options => !options.Enabled || options.Port is >= 1 and <= 65535,
        "Realtime:RabbitMq:Port 必须为 1 至 65535")
    .Validate(options => !options.Enabled || !string.IsNullOrWhiteSpace(options.HostName) &&
        !string.IsNullOrWhiteSpace(options.VirtualHost) && !string.IsNullOrWhiteSpace(options.UserName) &&
        !string.IsNullOrWhiteSpace(options.Password),
        "启用 RabbitMQ 时必须配置 HostName、VirtualHost、UserName 和 Password")
    .Validate(options => !options.Enabled || options.PrefetchCount > 0 &&
        !string.IsNullOrWhiteSpace(options.Exchange) && !string.IsNullOrWhiteSpace(options.Queue) &&
        !string.IsNullOrWhiteSpace(options.RetryQueue) && !string.IsNullOrWhiteSpace(options.DeadQueue),
        "启用 RabbitMQ 时队列名称不能为空且 PrefetchCount 必须大于零")
    .ValidateOnStart();
builder.Services.AddScoped<QuartzDashboardAccessFilter>();
builder.Services.AddRazorPages();
if (quartzOwner.Enabled)
{
    var quartzPath = QuartzPath.Resolve(builder.Environment.ContentRootPath, quartzOwner.DatabasePath);
    var quartzConnection = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
    {
        DataSource = quartzPath,
        Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadWriteCreate,
        Cache = Microsoft.Data.Sqlite.SqliteCacheMode.Shared,
        DefaultTimeout = 5
    }.ToString();
    builder.Services.AddSingleton<QuartzOwnerLease>();
    builder.Services.AddSingleton<QuartzStoreInitializer>();
    builder.Services.AddSingleton<QuartzExecutionHistoryStore>();
    builder.Services.AddSingleton<QuartzExecutionHistoryListener>();
    builder.Services.AddQuartz(quartz =>
    {
        quartz.UseDefaultThreadPool(10);
        quartz.ConfigureScheduler(settings =>
        {
            settings.InstanceName = "AI.Customer.Service";
            settings.InstanceId = "AI.Customer.Service.Owner";
            settings.GenerateInstanceId = false;
        });
        quartz.UsePersistentStore(store =>
        {
            store.UseSqlite(quartzConnection);
            store.UseExecutionHistory();
        });
        quartz.AddJobListener<QuartzExecutionHistoryListener>();
    });
    builder.Services.AddQuartzHostedService(options => options.WaitForJobsToComplete = true);
    builder.Services.AddHostedService<QuartzBootstrapWorker>();
}
builder.Services.AddAuthentication("VisitorOrBearer")
    .AddPolicyScheme("VisitorOrBearer", "访客凭据或正式登录", options =>
        options.ForwardDefaultSelector = context => context.Request.Headers.ContainsKey(ConversationCredentialHandler.Header)
            ? ConversationCredentialHandler.SchemeName : JwtBearerDefaults.AuthenticationScheme)
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, ConversationCredentialHandler>(ConversationCredentialHandler.SchemeName, _ => { })
    .AddJwtBearer(options =>
{
    options.MapInboundClaims = false;
    options.SaveToken = false;
    options.IncludeErrorDetails = false;
    if (!string.IsNullOrWhiteSpace(authentication.Authority))
    {
        options.Authority = authentication.Authority;
        options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
    }
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidIssuer = authentication.Issuer,
        ValidateAudience = true,
        ValidAudience = authentication.Audience,
        ValidateLifetime = true,
        RequireExpirationTime = true,
        ClockSkew = TimeSpan.Zero,
        ValidateIssuerSigningKey = true,
        RequireSignedTokens = true
    };
    if (!string.IsNullOrWhiteSpace(authentication.SigningKey))
    {
        if (Encoding.UTF8.GetByteCount(authentication.SigningKey) < 32)
        {
            throw new InvalidOperationException("Authentication:SigningKey 至少需要 32 字节");
        }
        options.TokenValidationParameters.IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(authentication.SigningKey));
    }
    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            if (context.Request.Path.StartsWithSegments(RealtimeHubAuthenticationDefaults.AgentPath) &&
                context.Request.Query.TryGetValue("access_token", out var values))
            {
                if (values.Count != 1 || string.IsNullOrWhiteSpace(values[0]))
                    context.Fail("SignalR access_token 查询参数必须且只能出现一次");
                else
                    context.Token = values[0];
            }
            return Task.CompletedTask;
        }
    };
})
    .AddJwtBearer(RealtimeHubAuthenticationDefaults.VisitorScheme, options =>
    {
        var visitorTicket = builder.Configuration.GetSection("Realtime:VisitorTicket").Get<VisitorRealtimeTicketOptions>() ?? new();
        var visitorTicketKey = Encoding.UTF8.GetBytes(visitorTicket.SigningKey);
        if (visitorTicketKey.Length < 32)
            throw new InvalidOperationException("Realtime:VisitorTicket:SigningKey 必须配置为至少 32 字节的独立密钥");
        options.MapInboundClaims = false;
        options.SaveToken = false;
        options.IncludeErrorDetails = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = visitorTicket.Issuer,
            ValidateAudience = true,
            ValidAudience = visitorTicket.Audience,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.Zero,
            ValidateIssuerSigningKey = true,
            RequireSignedTokens = true,
            IssuerSigningKey = new SymmetricSecurityKey(visitorTicketKey)
        };
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                if (context.Request.Path.StartsWithSegments(RealtimeHubAuthenticationDefaults.VisitorPath) &&
                    context.Request.Query.TryGetValue("access_token", out var values))
                {
                    if (values.Count != 1 || string.IsNullOrWhiteSpace(values[0]))
                    {
                        context.Fail("SignalR access_token 查询参数必须且只能出现一次");
                    }
                    else
                    {
                        context.Token = values[0];
                    }
                }
                return Task.CompletedTask;
            },
            OnAuthenticationFailed = context =>
            {
                context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                    .CreateLogger("VisitorRealtimeTicket").LogWarning("访客 Hub 票据验证失败 Failure={Failure}", context.Exception.GetType().Name);
                return Task.CompletedTask;
            }
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddControllers().AddJsonOptions(options =>
{
    options.JsonSerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
    options.JsonSerializerOptions.Converters.Add(new LocalDateTimeConverter());
});
builder.Services.Configure<ApiBehaviorOptions>(options =>
{
    options.InvalidModelStateResponseFactory = _ => new BadRequestObjectResult(new { code = "INVALID_ARGUMENT", message = "请求字段或格式无效" });
});
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
    options.SerializerOptions.Converters.Add(new LocalDateTimeConverter());
});
builder.Services.AddOpenApi();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<RequestAccess>();
builder.Services.AddSingleton(TimeProvider.System);
var signalR = builder.Services.AddSignalR(options =>
{
    options.KeepAliveInterval = TimeSpan.FromSeconds(15);
    options.ClientTimeoutInterval = TimeSpan.FromSeconds(45);
    options.MaximumReceiveMessageSize = 16 * 1024;
});
if (realtimeRedis.Enabled)
{
    if (string.IsNullOrWhiteSpace(realtimeRedis.ConnectionString))
        throw new InvalidOperationException("Realtime:Redis:Enabled=true 时必须配置 ConnectionString");
    if (string.IsNullOrWhiteSpace(realtimeRedis.ChannelPrefix))
        throw new InvalidOperationException("Realtime:Redis:ChannelPrefix 不能为空");
    signalR.AddStackExchangeRedis(realtimeRedis.ConnectionString, options =>
        options.Configuration.ChannelPrefix = RedisChannel.Literal(realtimeRedis.ChannelPrefix));
    builder.Services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(realtimeRedis.ConnectionString));
    builder.Services.AddSingleton<IRealtimeSubscriptionRegistry, RedisRealtimeSubscriptionRegistry>();
}
else
{
    builder.Services.AddSingleton<IRealtimeSubscriptionRegistry, InMemoryRealtimeSubscriptionRegistry>();
}
builder.Services.AddSingleton(new RealtimeInstanceIdentity(Guid.NewGuid().ToString("N")));
builder.Services.AddScoped<RealtimeSignalRDispatcher>();
builder.Services.AddSingleton<RealtimeConnectionMonitorWorker>();
builder.Services.AddHostedService(services => services.GetRequiredService<RealtimeConnectionMonitorWorker>());
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddOptions<ModelOptions>().Bind(builder.Configuration.GetSection("Model"))
    .Validate(x => x.TimeoutSeconds is >= 5 and <= 240, "模型超时必须为 5 至 240 秒").ValidateOnStart();
builder.Services.AddHttpClient<IChatModel, AgentFrameworkChatModel>(client => client.Timeout = Timeout.InfiniteTimeSpan)
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(5) });
builder.Services.AddOptions<CustomerServiceOptions>().Bind(builder.Configuration.GetSection("CustomerService"))
    .Validate(x => x.Capacity is >= 1 and <= 100 && x.ProposalTtlMinutes is >= 1 and <= 1440 &&
        x.SurveyTtlMinutes is >= 1 and <= 1440, "客服容量或有效期配置超出合法范围").ValidateOnStart();
builder.Services.AddScoped<ConversationRuntime>();
builder.Services.AddScoped<ConversationAccessService>();
builder.Services.AddScoped<AccessService>();
builder.Services.AddScoped<ConfigurationService>();
builder.Services.AddScoped<GroupRoutingService>();
builder.Services.AddScoped<ChatNotificationService>();
builder.Services.AddScoped<CommandJournal>();
builder.Services.AddScoped<HandoffService>();
builder.Services.AddScoped<HandoffNotificationService>();
builder.Services.AddScoped<ReceptionService>();
builder.Services.AddScoped<MessagingService>();
builder.Services.AddScoped<WaitingService>();
builder.Services.AddScoped<AvailabilityService>();
builder.Services.AddScoped<FollowupService>();
builder.Services.AddScoped<InboxService>();
builder.Services.AddScoped<SurveyService>();
builder.Services.AddScoped<ChatService>();
builder.Services.AddScoped<ReliableTaskProcessor>();
builder.Services.AddScoped<RealtimeOutboxProcessor>();
builder.Services.AddScoped<ExportService>();
builder.Services.AddSingleton<ConversationXlsxWriter>();
builder.Services.AddScoped<MetricsService>();
if (realtimeBroker.Enabled)
{
    builder.Services.AddHostedService<RealtimeOutboxRelayWorker>();
    builder.Services.AddHostedService<RealtimeEventConsumerWorker>();
}

var app = builder.Build();
if (realtimeRedis.Enabled)
{
    var redisVersionConfiguration = ConfigurationOptions.Parse(realtimeRedis.ConnectionString);
    redisVersionConfiguration.AllowAdmin = true;
    using var redisVersionConnection = await ConnectionMultiplexer.ConnectAsync(redisVersionConfiguration);
    RealtimeRedisVersionValidator.Validate(redisVersionConnection);
    _ = app.Services.GetRequiredService<IConnectionMultiplexer>();
}
// 数据库初始化只对空库建表。
await using (var scope = app.Services.CreateAsyncScope())
{
    var database = scope.ServiceProvider.GetRequiredService<DatabaseOptions>();
    var db = scope.ServiceProvider.GetRequiredService<CustomerServiceDbContext>();
    if (database.Provider == "Sqlite")
    {
        var directory = Path.Combine(app.Environment.ContentRootPath, "data", "runtime");
        Directory.CreateDirectory(directory);
    }
    if (database.Initialize)
    {
        await db.Database.EnsureCreatedAsync();
    }
}
if (quartzOwner.Enabled)
{
    await app.Services.GetRequiredService<QuartzStoreInitializer>().InitializeAsync(CancellationToken.None);
}
app.UseMiddleware<BusinessExceptionMiddleware>();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
if (!quartzOwner.Enabled)
{
    app.Use(async (context, next) =>
    {
        if (context.Request.Path.StartsWithSegments("/api/quartz"))
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await context.Response.WriteAsJsonAsync(new { code = "SCHEDULER_OWNER_UNAVAILABLE", message = "Quartz Scheduler Owner 不可用" });
            return;
        }
        await next();
    });
}
app.MapControllers();
app.MapRazorPages();
app.MapHub<AgentRealtimeHub>(RealtimeHubAuthenticationDefaults.AgentPath, options => options.CloseOnAuthenticationExpiration = true)
    .RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme });
app.MapHub<VisitorRealtimeHub>(RealtimeHubAuthenticationDefaults.VisitorPath, options => options.CloseOnAuthenticationExpiration = true)
    .RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = RealtimeHubAuthenticationDefaults.VisitorScheme });
app.MapGet("/health", () => new { status = "Healthy", application = "AI.Customer.Service", framework = ".NET 10" }).AllowAnonymous();
app.MapGet("/api/auth/config", () => new
{
    authority = authentication.Authority,
    clientId = authentication.ClientId,
    scope = authentication.Scope,
    localLoginAvailable = builder.Environment.IsDevelopment() && localAuthentication.Enabled,
    localAccountId = builder.Environment.IsDevelopment() && localAuthentication.Enabled ? localAuthentication.AccountId : null
}).AllowAnonymous();
if (builder.Environment.IsDevelopment() && localAuthentication.Enabled)
{
    app.MapPost("/api/auth/local-login", (HttpContext context, LocalAuthenticationTokenIssuer issuer) =>
    {
        var token = issuer.Issue();
        context.Response.Headers.CacheControl = "no-store";
        return Results.Ok(token);
    }).AllowAnonymous();
}
app.MapFallbackToFile("/b/{*path:nonfile}", "index.html");
app.MapFallbackToFile("/c/{*path:nonfile}", "index.html");
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}
await app.RunAsync();

/// <summary>
/// WebApplicationFactory 的公开应用入口，生产启动由顶层语句负责。
/// </summary>
public partial class Program;
