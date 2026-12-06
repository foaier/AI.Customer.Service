namespace AI.Customer.Service.Web.Quartz;

/// <summary>
/// 单一 Quartz Scheduler Owner 的本地持久化配置。
/// </summary>
public sealed class QuartzOwnerOptions
{
    /// <summary>
    /// 获取或设置当前 Web 实例是否负责打开 JobStore 并执行调度。
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// 获取或设置持久化 SQLite 数据库路径。
    /// </summary>
    public string DatabasePath { get; set; } = "data/runtime/quartz-v2.db";

    /// <summary>
    /// 获取或设置执行历史保留天数。
    /// </summary>
    public int HistoryRetentionDays { get; set; } = 90;
}

/// <summary>
/// 限制 Quartz 管理 API 的管理员账号白名单。
/// </summary>
public sealed class QuartzDashboardOptions
{
    /// <summary>
    /// 获取或设置允许使用管理 API 的 accountId 集合；空集合拒绝所有管理请求。
    /// </summary>
    public string[] AllowedAccountIds { get; set; } = [];
}

/// <summary>
/// Quartz 本地 SQLite 路径与进程独占锁的解析规则。
/// </summary>
public static class QuartzPath
{
    /// <summary>
    /// 根据应用内容根目录解析配置中的数据库路径。
    /// </summary>
    /// <param name="contentRoot">
    /// Web 应用内容根目录。
    /// </param>
    /// <param name="databasePath">
    /// 相对或绝对 SQLite 文件路径。
    /// </param>
    /// <returns>
    /// 标准化后的绝对文件路径。
    /// </returns>
    public static string Resolve(string contentRoot, string databasePath)
    {
        if (string.IsNullOrWhiteSpace(databasePath)) throw new InvalidOperationException("Quartz:Owner:DatabasePath 不能为空");
        return Path.GetFullPath(Path.IsPathRooted(databasePath) ? databasePath : Path.Combine(contentRoot, databasePath));
    }
}
