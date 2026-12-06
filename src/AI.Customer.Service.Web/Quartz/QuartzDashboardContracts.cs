namespace AI.Customer.Service.Web.Quartz;

/// <summary>
/// 新建安全白名单中的 Quartz 内置任务。
/// </summary>
/// <param name="TypeId">
/// 固定任务类型标识。
/// </param>
/// <param name="Name">
/// 调度任务名称。
/// </param>
/// <param name="Group">
/// 调度任务分组。
/// </param>
public sealed record QuartzJobCreateRequest(string TypeId, string Name, string Group = "manual");

/// <summary>
/// 创建或修改 Cron/Simple 调度计划的完整输入。
/// </summary>
/// <param name="JobGroup">
/// 任务分组。
/// </param>
/// <param name="JobName">
/// 已注册的任务名称。
/// </param>
/// <param name="ScheduleType">
/// cron 或 simple。
/// </param>
/// <param name="CronExpression">
/// Quartz Cron 表达式。
/// </param>
/// <param name="TimeZoneId">
/// Cron 计划的明确时区 ID。
/// </param>
/// <param name="RepeatIntervalSeconds">
/// Simple Trigger 重复间隔秒数。
/// </param>
/// <param name="RepeatCount">
/// Simple Trigger 重复次数，零表示仅执行一次。
/// </param>
/// <param name="MisfirePolicy">
/// 显式 misfire 策略名称。
/// </param>
/// <param name="StartAt">
/// 可选计划起始时刻。
/// </param>
/// <param name="EndAt">
/// 可选计划结束时刻。
/// </param>
/// <param name="CalendarName">
/// 可选排除日历名称。
/// </param>
public sealed record QuartzTriggerRequest(string JobGroup, string JobName, string ScheduleType, string? CronExpression,
    string? TimeZoneId, int? RepeatIntervalSeconds, int? RepeatCount, string MisfirePolicy,
    DateTimeOffset? StartAt = null, DateTimeOffset? EndAt = null, string? CalendarName = null);

/// <summary>
/// 创建或修改指定时区的节假日排除日历。
/// </summary>
/// <param name="TimeZoneId">
/// 应用日历时区。
/// </param>
/// <param name="ExcludedDates">
/// 按 ISO 日期格式表示的排除日期。
/// </param>
public sealed record QuartzCalendarRequest(string TimeZoneId, string[] ExcludedDates);

/// <summary>
/// 危险调度删除操作的明确确认标记。
/// </summary>
/// <param name="Confirm">
/// 请求是否已由管理员确认。
/// </param>
public sealed record QuartzDeleteConfirmation(bool Confirm);

/// <summary>
/// Dashboard 中用于安全展示任务定义的摘要。
/// </summary>
/// <param name="Group">
/// 任务分组。
/// </param>
/// <param name="Name">
/// 任务名称。
/// </param>
/// <param name="TypeId">
/// 已知类型目录标识或 unknown。
/// </param>
/// <param name="Description">
/// 管理员可见说明。
/// </param>
/// <param name="Durable">
/// 没有触发器时是否保留任务。
/// </param>
/// <param name="ConcurrentExecutionDisallowed">
/// 同一个任务定义是否禁止并发。
/// </param>
/// <param name="Status">
/// 由关联触发器状态归纳出的任务状态。
/// </param>
/// <param name="TriggerCount">
/// 关联触发器数量。
/// </param>
public sealed record QuartzJobSummary(string Group, string Name, string TypeId, string? Description, bool Durable,
    bool ConcurrentExecutionDisallowed, string Status, int TriggerCount);

/// <summary>
/// Dashboard 中安全展示的计划和触发器状态。
/// </summary>
/// <param name="Group">
/// 触发器分组。
/// </param>
/// <param name="Name">
/// 触发器名称。
/// </param>
/// <param name="JobGroup">
/// 关联任务分组。
/// </param>
/// <param name="JobName">
/// 关联任务名称。
/// </param>
/// <param name="Type">
/// Cron 或 Simple 计划类型。
/// </param>
/// <param name="State">
/// Quartz 触发器状态。
/// </param>
/// <param name="NextFireAt">
/// 下次计划执行时刻。
/// </param>
/// <param name="PreviousFireAt">
/// 上次计划执行时刻。
/// </param>
/// <param name="StartAt">
/// 计划起始时刻。
/// </param>
/// <param name="EndAt">
/// 计划结束时刻。
/// </param>
/// <param name="TimeZoneId">
/// Cron 时区标识。
/// </param>
/// <param name="MisfirePolicy">
/// 计划错过执行时的策略。
/// </param>
/// <param name="CalendarName">
/// 排除日历名称。
/// </param>
/// <param name="Schedule">
/// 已校验的 Cron 表达式或重复间隔摘要。
/// </param>
/// <param name="RepeatIntervalSeconds">
/// Simple Trigger 的重复间隔秒数。
/// </param>
/// <param name="RepeatCount">
/// Simple Trigger 的重复次数。
/// </param>
public sealed record QuartzTriggerSummary(string Group, string Name, string JobGroup, string JobName, string Type, string State,
    DateTimeOffset? NextFireAt, DateTimeOffset? PreviousFireAt, DateTimeOffset StartAt, DateTimeOffset? EndAt,
    string? TimeZoneId, string MisfirePolicy, string? CalendarName, string Schedule,
    int? RepeatIntervalSeconds, int? RepeatCount);

/// <summary>
/// Dashboard 中安全展示的日历摘要。
/// </summary>
/// <param name="Name">
/// 调度日历名称。
/// </param>
/// <param name="Type">
/// Holiday 或 Other 日历类别。
/// </param>
/// <param name="TimeZoneId">
/// 日历时区。
/// </param>
/// <param name="ExcludedDates">
/// 已排除的节假日日期。
/// </param>
/// <param name="Description">
/// 日历说明。
/// </param>
public sealed record QuartzCalendarSummary(string Name, string Type, string? TimeZoneId, IReadOnlyList<string> ExcludedDates, string? Description);

/// <summary>
/// 单次正在执行的 Quartz 任务摘要，不包含 JobDataMap。
/// </summary>
/// <param name="FireInstanceId">
/// 本次触发标识。
/// </param>
/// <param name="JobGroup">
/// 任务分组。
/// </param>
/// <param name="JobName">
/// 任务名称。
/// </param>
/// <param name="TriggerGroup">
/// 触发器分组。
/// </param>
/// <param name="TriggerName">
/// 触发器名称。
/// </param>
/// <param name="StartedAt">
/// 实际开始执行时刻。
/// </param>
public sealed record QuartzRunningJob(string FireInstanceId, string JobGroup, string JobName, string TriggerGroup, string TriggerName, DateTimeOffset StartedAt);
