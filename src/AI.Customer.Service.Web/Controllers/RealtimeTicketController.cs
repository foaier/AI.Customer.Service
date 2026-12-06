using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using AI.Customer.Service.Common;
using AI.Customer.Service.Service;
using AI.Customer.Service.Web.Realtime;
using AI.Customer.Service.Web.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace AI.Customer.Service.Web.Controllers;

/// <summary>
/// 使用访客现有会话凭据换取短时 SignalR 连接票据。
/// </summary>
/// <param name="request">
/// 已验证的访客主体。
/// </param>
/// <param name="access">
/// 当前访客会话访问校验。
/// </param>
/// <param name="authentication">
/// JWT 账号声明名。
/// </param>
/// <param name="ticketOptions">
/// Hub 短期票据签发配置。
/// </param>
[ApiController, Authorize, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class RealtimeTicketController(RequestAccess request, AccessService access,
    IOptions<AuthenticationOptions> authentication, IOptions<VisitorRealtimeTicketOptions> ticketOptions) : ControllerBase
{
    /// <summary>
    /// 校验现有会话授权并签发限制到该会话的短期 Hub 凭据。
    /// </summary>
    [HttpPost("api/customer-service/realtime/visitor-ticket")]
    public async Task<object> Issue(VisitorTicketCommand command, CancellationToken ct)
    {
        var actor = request.Actor;
        var conversationId = Guard.Text(command.ConversationId, "会话");
        if (actor.GuestConversationId is not null && actor.GuestConversationId != conversationId)
            throw BusinessException.Forbidden("匿名凭据不能申请其它会话的实时票据");
        var scope = await access.VisitorAsync(actor, conversationId, ct);
        if (actor.GuestConversationId is null) await access.RequireAccountAsync(actor, ct);

        var config = ticketOptions.Value;
        if (Encoding.UTF8.GetByteCount(config.SigningKey) < 32)
            throw BusinessException.Unavailable("访客实时票据尚未配置签名密钥");
        if (config.LifetimeSeconds is < 30 or > 300)
            throw new InvalidOperationException("Realtime:VisitorTicket:LifetimeSeconds 必须为 30 至 300 秒");

        var now = TimeProvider.System.GetUtcNow();
        var expires = now.AddSeconds(config.LifetimeSeconds);
        var accountId = Guard.Text(actor.AccountId, "认证账号");
        var claims = new ClaimsIdentity([
            new Claim(authentication.Value.AccountClaim, accountId),
            new Claim("conversation_id", conversationId),
            new Claim("assistant_config_id", scope.AssistantConfigId),
            new Claim("realtime_guest", actor.GuestConversationId is null ? "false" : "true"),
            new Claim(JwtRegisteredClaimNames.Jti, Guard.Id("visitor_hub_ticket"))
        ]);
        var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(config.SigningKey)), SecurityAlgorithms.HmacSha256);
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = config.Issuer,
            Audience = config.Audience,
            Subject = claims,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            SigningCredentials = credentials
        };
        return new { token = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityTokenHandler().CreateToken(descriptor)), expiresAt = expires };
    }
}

/// <summary>
/// 访客短期实时票据的会话范围请求。
/// </summary>
/// <param name="ConversationId">
/// 需按现有凭据授权的会话标识。
/// </param>
public sealed record VisitorTicketCommand(string ConversationId);
