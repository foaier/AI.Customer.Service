namespace AI.Customer.Service.Common;

/// <summary>
/// 统一解释数据库和外部输入的服务器本地时间。
/// </summary>
public static class LocalTime
{
    /// <summary>
    /// 数据库无时区时间保持原时分秒，带时区时间转换为服务器当地时间。
    /// </summary>
    public static DateTime Normalize(DateTime value) => value.Kind == DateTimeKind.Unspecified
        ? DateTime.SpecifyKind(value, DateTimeKind.Local)
        : value.ToLocalTime();
}
