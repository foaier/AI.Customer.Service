using System.Security.Claims;
using AI.Customer.Service.Common;
using AI.Customer.Service.Domain.Models;
using AI.Customer.Service.Domain.Ports;
using AI.Customer.Service.Service;
using Microsoft.Extensions.Options;

namespace AI.Customer.Service.Web.Security;

/// <summary>
/// Web 身份解析，归属只能来自已验证声明和持久会话，不读取身份自报头。
/// </summary>
/// <param name="accessor">
/// 当前请求。
/// </param>
/// <param name="options">
/// 认证声明映射。
/// </param>
/// <param name="access">
/// 业务准入端口。
/// </param>
/// <param name="conversations">
/// 会话范围只读端口。
/// </param>
public sealed class RequestAccess(IHttpContextAccessor accessor, IOptions<AuthenticationOptions> options,
    AccessService access, IConversationRepository conversations)
{
    /// <summary>
    /// 取得已验证主体及服务端追踪号。
    /// </summary>
    public Actor Actor => Resolve(accessor.HttpContext?.User ?? new ClaimsPrincipal(),
        accessor.HttpContext?.TraceIdentifier ?? Guard.Id("trace"), options.Value);

    /// <summary>
    /// 从已验证的身份声明构造业务主体和追踪信息。
    /// </summary>
    public static Actor Resolve(ClaimsPrincipal principal, string trace, AuthenticationOptions options)
    {
        if (principal.Identity?.IsAuthenticated != true)
        {
            throw new BusinessException("UNAUTHENTICATED", "需要正式登录", 401);
        }
        var account = principal.FindFirstValue(options.AccountClaim);
        if (string.IsNullOrWhiteSpace(account)) throw new BusinessException("UNAUTHENTICATED", "登录声明缺少账号", 401);
        var guestSession = principal.Identity.AuthenticationType == ConversationCredentialHandler.SchemeName
            ? principal.FindFirstValue("conversation_id") : null;
        return new(Guard.Text(account, "认证账号"), trace, guestSession);
    }

    /// <summary>
    /// 按原访客持久关系授权。
    /// </summary>
    public Task<Scope> VisitorAsync(string id, CancellationToken ct) => access.VisitorAsync(Actor, id, ct);

    /// <summary>
    /// 每次客服 HTTP 即时核验外部账号组织，再解析完整会话范围。
    /// </summary>
    public async Task<Scope> AgentAsync(string id, CancellationToken ct)
    {
        await access.RequireAccountAsync(Actor, ct);
        return await access.AgentScopeAsync(id, conversations, ct);
    }

    /// <summary>
    /// 队列及在线操作核验外部账号、助手归属及本地成员。
    /// </summary>
    public Task AgentListAsync(string assistant, CancellationToken ct) => access.RequireAgentAsync(Actor, assistant, ct);

    /// <summary>
    /// 校验管理账号白名单及用户中心有效性，匿名会话和普通登录账号不能管理配置或导出会话。
    /// </summary>
    public Task<Member> ManagerAsync(CancellationToken ct)
    {
        var actor = Actor;
        if (actor.GuestConversationId is not null ||
            !options.Value.ManagerAccountIds.Any(account => string.Equals(account.Trim(), actor.AccountId, StringComparison.Ordinal)))
            throw BusinessException.Forbidden("当前账号无权管理客服配置或导出会话");
        return access.RequireAccountAsync(actor, ct);
    }
}
