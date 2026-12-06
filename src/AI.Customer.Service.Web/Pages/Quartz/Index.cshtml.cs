using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AI.Customer.Service.Web.Pages.Quartz;

/// <summary>
/// 只承载 Quartz Dashboard 空壳页面，调度信息由受保护的 API 提供。
/// </summary>
public sealed class IndexModel : PageModel
{
    /// <summary>
    /// 呈现不包含 Scheduler 状态或任务数据的客户端管理页。
    /// </summary>
    public void OnGet()
    {
    }
}
