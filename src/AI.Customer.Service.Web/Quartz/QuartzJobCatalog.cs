using Quartz;
using AI.Customer.Service.Service.Workers;

namespace AI.Customer.Service.Web.Quartz;

/// <summary>
/// 固定的内置业务扫描任务目录，不接受任意程序集类型名或任务参数。
/// </summary>
public static class QuartzJobCatalog
{
    /// <summary>
    /// 固定内置任务及安全的 Dashboard 类型标识。
    /// </summary>
    public static IReadOnlyDictionary<string, Type> Types { get; } = new Dictionary<string, Type>(StringComparer.Ordinal)
    {
        ["reliable-task-dispatch"] = typeof(ReliableTaskDispatchJob),
        ["survey-recovery"] = typeof(SurveyRecoveryJob),
        ["auto-close"] = typeof(AutoCloseJob)
    };

    /// <summary>
    /// 获取 Quartz 使用的内置任务分组。
    /// </summary>
    public const string BuiltinGroup = "system";

    /// <summary>
    /// 判断任务键是否属于可禁用并恢复的内置扫描任务。
    /// </summary>
    /// <param name="key">
    /// Quartz 任务键。
    /// </param>
    /// <returns>
    /// <see langword="true" /> 表示任务键属于内置目录。
    /// </returns>
    public static bool IsBuiltin(JobKey key) => key.Group == BuiltinGroup && Types.ContainsKey(key.Name);

    /// <summary>
    /// 从安全目录解析 Dashboard 允许使用的任务实现类型。
    /// </summary>
    /// <param name="typeId">
    /// 固定类型标识。
    /// </param>
    /// <returns>
    /// 注册在应用中的 Quartz 任务类型。
    /// </returns>
    /// <exception cref="ArgumentException">
    /// 类型标识不在内置目录中。
    /// </exception>
    public static Type Resolve(string typeId) => Types.TryGetValue(typeId, out var type)
        ? type
        : throw new ArgumentException("任务类型未注册", nameof(typeId));
}
