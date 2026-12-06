namespace AI.Customer.Service.Web.Security;

/// <summary>
/// 本地开发测试登录开关及固定测试账号。
/// </summary>
public sealed class LocalAuthenticationOptions
{
    /// <summary>
    /// 是否开放仅供 Development 环境使用的本地测试登录端点。
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// 本地登录签发给受保护 API 的固定测试账号标识。
    /// </summary>
    public string AccountId { get; set; } = "local-test-admin";
}
