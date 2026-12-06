using Microsoft.Extensions.Options;

namespace AI.Customer.Service.Web.Quartz;

/// <summary>
/// 以独占锁文件保证单个本地 Quartz SQLite Scheduler Owner。
/// </summary>
public sealed class QuartzOwnerLease : IDisposable
{
    private readonly FileStream stream;

    /// <summary>
    /// 获取已锁定的 Quartz SQLite 数据库文件路径。
    /// </summary>
    public string DatabasePath { get; }

    /// <summary>
    /// 初始化独占锁，并确保 SQLite 数据目录已创建。
    /// </summary>
    /// <param name="options">
    /// Quartz Owner 路径配置。
    /// </param>
    /// <param name="environment">
    /// Web 应用内容根目录。
    /// </param>
    public QuartzOwnerLease(IOptions<QuartzOwnerOptions> options, IWebHostEnvironment environment)
    {
        DatabasePath = QuartzPath.Resolve(environment.ContentRootPath, options.Value.DatabasePath);
        var directory = Path.GetDirectoryName(DatabasePath)!;
        Directory.CreateDirectory(directory);
        try
        {
            stream = new FileStream(DatabasePath + ".owner.lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException error)
        {
            throw new InvalidOperationException("Quartz SQLite 已由另一个 Scheduler Owner 持有，拒绝并发打开", error);
        }
    }

    /// <summary>
    /// 释放单实例锁文件。
    /// </summary>
    public void Dispose()
    {
        stream.Dispose();
    }
}
