using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AI.Customer.Service.Tests;

/// <summary>
/// 验证仅显式启用的 Development 本地测试登录及其 JWT API 授权。
/// </summary>
[TestClass]
public sealed class LocalAuthenticationTests
{
    /// <summary>
    /// 验证默认关闭时本地登录端点未映射。
    /// </summary>
    [TestMethod]
    public async Task LocalLoginEndpointIsUnavailableWhenDisabled()
    {
        using var application = new TestApplication();
        using var client = application.CreateClient();

        using var response = await client.PostAsync("/api/auth/local-login", null);

        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>
    /// 验证启用本地测试登录后签发的固定账号令牌可访问 Quartz 管理 API。
    /// </summary>
    [TestMethod]
    public async Task LocalLoginIssuesApiTokenForConfiguredTestAdministrator()
    {
        using var application = new TestApplication { LocalAuthenticationEnabled = true, QuartzOwnerEnabled = true };
        using var client = application.CreateClient();

        using var configuration = await client.GetAsync("/api/auth/config");
        Assert.AreEqual(HttpStatusCode.OK, configuration.StatusCode);
        var configurationJson = await configuration.Content.ReadAsStringAsync();
        StringAssert.Contains(configurationJson, "\"localLoginAvailable\":true", configurationJson);

        using var login = await client.PostAsync("/api/auth/local-login", null);
        Assert.AreEqual(HttpStatusCode.OK, login.StatusCode, await login.Content.ReadAsStringAsync());
        var result = await login.Content.ReadFromJsonAsync<JsonElement>();
        var token = result.GetProperty("accessToken").GetString();
        Assert.IsFalse(string.IsNullOrWhiteSpace(token));

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);
        Assert.AreEqual("quartz-admin", jwt.Claims.Single(claim => claim.Type == "accountId").Value);
        Assert.IsTrue(jwt.ValidTo > DateTime.UtcNow && jwt.ValidTo <= DateTime.UtcNow.AddMinutes(61));

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var dashboard = await client.GetAsync("/api/quartz/scheduler");
        Assert.AreEqual(HttpStatusCode.OK, dashboard.StatusCode, await dashboard.Content.ReadAsStringAsync());
    }
}
