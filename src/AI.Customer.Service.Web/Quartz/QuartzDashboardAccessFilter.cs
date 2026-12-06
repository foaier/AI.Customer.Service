using System.Security.Claims;
using AI.Customer.Service.Web.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace AI.Customer.Service.Web.Quartz;

/// <summary>
/// 对每个 Quartz 管理 API 请求核验 Owner 状态和 JWT accountId 白名单。
/// </summary>
/// <param name="dashboard">
/// 调度管理账号白名单。
/// </param>
/// <param name="owner">
/// 本实例 Quartz Owner 状态。
/// </param>
/// <param name="authentication">
/// accountId JWT 声明名。
/// </param>
public sealed class QuartzDashboardAccessFilter(IOptions<QuartzDashboardOptions> dashboard, IOptions<QuartzOwnerOptions> owner,
    IOptions<AuthenticationOptions> authentication) : IAsyncActionFilter
{
    /// <summary>
    /// 拒绝非 Owner、未列入白名单或缺少账号声明的调度管理请求。
    /// </summary>
    public Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (!owner.Value.Enabled)
        {
            context.Result = new ObjectResult(new { code = "SCHEDULER_OWNER_UNAVAILABLE", message = "Quartz Scheduler Owner 不可用" }) { StatusCode = StatusCodes.Status503ServiceUnavailable };
            return Task.CompletedTask;
        }
        var accountId = context.HttpContext.User.FindFirstValue(authentication.Value.AccountClaim);
        var allowed = dashboard.Value.AllowedAccountIds
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value.Trim())
            .ToHashSet(StringComparer.Ordinal);
        if (accountId is null || allowed.Count == 0 || !allowed.Contains(accountId))
        {
            context.Result = new ObjectResult(new { code = "QUARTZ_ADMIN_FORBIDDEN", message = "当前账号无权管理定时任务" }) { StatusCode = StatusCodes.Status403Forbidden };
            return Task.CompletedTask;
        }
        return ContinueAsync(next);
    }

    /// <summary>
    /// 继续执行已通过管理权限检查的 API 动作。
    /// </summary>
    private static async Task ContinueAsync(ActionExecutionDelegate next) => await next();
}
