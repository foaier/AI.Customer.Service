using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace AI.Customer.Service.Web.Security;

/// <summary>
/// 为已启用的本地测试登录生成短期、固定账号的 API 访问令牌。
/// </summary>
/// <param name="configuration">
/// 本地测试账号及 JWT 验证配置。
/// </param>
public sealed class LocalAuthenticationTokenIssuer(IConfiguration configuration)
{
    /// <summary>
    /// 生成有效期一小时且不接受客户端账号输入的本地测试 JWT。
    /// </summary>
    /// <returns>
    /// 带有固定本地账号声明和过期时间的 Bearer 令牌。
    /// </returns>
    public LocalAuthenticationToken Issue()
    {
        var authentication = configuration.GetSection("Authentication").Get<AuthenticationOptions>() ?? new();
        var local = configuration.GetSection("LocalAuthentication").Get<LocalAuthenticationOptions>() ?? new();
        var now = DateTime.UtcNow;
        var expiresAt = now.AddHours(1);
        var token = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: authentication.Issuer,
            audience: authentication.Audience,
            claims: [new Claim(authentication.AccountClaim, local.AccountId)],
            notBefore: now,
            expires: expiresAt,
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(authentication.SigningKey)),
                SecurityAlgorithms.HmacSha256)));
        return new LocalAuthenticationToken(token, local.AccountId, expiresAt);
    }
}

/// <summary>
/// 本地测试登录端点返回的短期 Bearer 令牌。
/// </summary>
/// <param name="AccessToken">
/// 供当前测试环境调用 API 和 SignalR Hub 的 JWT。
/// </param>
/// <param name="AccountId">
/// 固定测试账号标识。
/// </param>
/// <param name="ExpiresAt">
/// 令牌失效时间。
/// </param>
public sealed record LocalAuthenticationToken(string AccessToken, string AccountId, DateTime ExpiresAt);
