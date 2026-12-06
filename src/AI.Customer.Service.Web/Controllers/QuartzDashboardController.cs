using System.Globalization;
using System.Text.RegularExpressions;
using AI.Customer.Service.Web.Quartz;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Quartz;
using Quartz.Impl.Calendar;

namespace AI.Customer.Service.Web.Controllers;

/// <summary>
/// 向白名单管理员提供经过类型限制的 Quartz Scheduler、Job、Trigger、Calendar 和历史管理 API。
/// </summary>
/// <param name="services">
/// 只在 Owner API 请求通过权限过滤后解析 Scheduler。
/// </param>
/// <param name="history">
/// Quartz SQLite 中的脱敏执行历史。
/// </param>
/// <param name="store">
/// Quartz 的 SQLite 数据库连接配置。
/// </param>
[ApiController]
[Route("api/quartz")]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
[ServiceFilter(typeof(QuartzDashboardAccessFilter))]
public sealed partial class QuartzDashboardController(IServiceProvider services, QuartzExecutionHistoryStore history, QuartzStoreInitializer store) : ControllerBase
{
    /// <summary>
    /// 查询 Scheduler 健康状态、持久存储及执行线程概况。
    /// </summary>
    [HttpGet("scheduler")]
    public async Task<IActionResult> Scheduler(CancellationToken ct)
    {
        var scheduler = await SchedulerAsync(ct);
        var metadata = await scheduler.GetMetadata(ct);
        var status = await scheduler.GetStatus(ct);
        var running = await scheduler.QueryFireInstances(new FireInstanceQuery { State = FireInstanceState.Executing, Take = 500 }, ct);
        return Ok(new
        {
            schedulerName = scheduler.SchedulerName,
            status = status.ToString(),
            isPaused = status == SchedulerStatus.Standby,
            schedulerInstanceId = scheduler.SchedulerInstanceId,
            storeType = metadata.JobStoreTypeName,
            persistent = metadata.JobStorePersistent,
            clustered = metadata.JobStoreClustered,
            threadPoolSize = metadata.ThreadPoolSize,
            jobsExecuted = metadata.JobsExecuted,
            currentlyExecuting = running.Items.Count
        });
    }

    /// <summary>
    /// 暂停 Scheduler 的所有计划触发。
    /// </summary>
    [HttpPost("scheduler/pause")]
    public async Task<IActionResult> PauseScheduler(CancellationToken ct)
    {
        await (await SchedulerAsync(ct)).Standby(ct);
        return NoContent();
    }

    /// <summary>
    /// 恢复 Scheduler 的全部计划触发。
    /// </summary>
    [HttpPost("scheduler/resume")]
    public async Task<IActionResult> ResumeScheduler(CancellationToken ct)
    {
        await (await SchedulerAsync(ct)).Start(ct);
        return NoContent();
    }

    /// <summary>
    /// 按关键字查询注册任务及其触发器状态。
    /// </summary>
    /// <param name="search">
    /// 可选的任务名、分组或类型筛选词。
    /// </param>
    /// <param name="status">
    /// 可选的任务状态：ACTIVE、PAUSED、COMPLETE、ERROR、BLOCKED、MIXED、UNSCHEDULED 或 DISABLED。
    /// </param>
    /// <param name="ct">
    /// 请求取消令牌。
    /// </param>
    [HttpGet("jobs")]
    public async Task<IActionResult> Jobs([FromQuery] string? search, [FromQuery] string? status, CancellationToken ct)
    {
        var statusFilter = status?.Trim().ToUpperInvariant();
        if (!string.IsNullOrEmpty(statusFilter) && !JobStatuses.Contains(statusFilter, StringComparer.Ordinal))
            return BadRequest(new { code = "INVALID_JOB_STATUS" });
        var scheduler = await SchedulerAsync(ct);
        var jobHeaders = await ReadAllJobsAsync(scheduler, ct);
        var triggerHeaders = await ReadAllTriggersAsync(scheduler, ct);
        var searchValue = search?.Trim();
        var result = new List<QuartzJobSummary>(jobHeaders.Count);
        foreach (var header in jobHeaders)
        {
            var detail = await scheduler.GetJobDetail(header.Key, ct);
            if (detail is null) continue;
            var triggers = triggerHeaders.Where(trigger => trigger.JobKey == header.Key).ToArray();
            var typeId = TypeId(detail.JobType.Type);
            if (!string.IsNullOrEmpty(searchValue) &&
                !string.Join(' ', header.Key.Group, header.Key.Name, typeId, detail.Description).Contains(searchValue, StringComparison.OrdinalIgnoreCase)) continue;
            var summary = new QuartzJobSummary(header.Key.Group, header.Key.Name, typeId, detail.Description, detail.Durable,
                detail.ConcurrentExecutionDisallowed, JobStatus(triggers.Select(trigger => trigger.State).ToArray()), triggers.Length);
            if (!string.IsNullOrEmpty(statusFilter) && !string.Equals(summary.Status, statusFilter, StringComparison.Ordinal)) continue;
            result.Add(summary);
        }
        return Ok(result.OrderBy(value => value.Group, StringComparer.Ordinal).ThenBy(value => value.Name, StringComparer.Ordinal));
    }

    /// <summary>
    /// 查询已从 Scheduler 删除、可由管理员显式恢复的内置扫描任务。
    /// </summary>
    /// <param name="ct">
    /// Scheduler 查询取消令牌。
    /// </param>
    [HttpGet("jobs/builtins")]
    public async Task<IActionResult> MissingBuiltinJobs(CancellationToken ct)
    {
        var scheduler = await SchedulerAsync(ct);
        var missing = new List<object>();
        foreach (var (typeId, _) in QuartzJobCatalog.Types)
        {
            var key = new JobKey(typeId, QuartzJobCatalog.BuiltinGroup);
            if (!await scheduler.Exists(key, ct))
                missing.Add(new { group = key.Group, name = key.Name, typeId });
        }
        return Ok(missing);
    }

    /// <summary>
    /// 查看任务详情和当前关联的触发计划。
    /// </summary>
    /// <param name="group">
    /// Quartz 任务分组。
    /// </param>
    /// <param name="name">
    /// Quartz 任务名称。
    /// </param>
    /// <param name="ct">
    /// 请求取消令牌。
    /// </param>
    [HttpGet("jobs/{group}/{name}")]
    public async Task<IActionResult> Job(string group, string name, CancellationToken ct)
    {
        var key = Key(group, name);
        var scheduler = await SchedulerAsync(ct);
        var detail = await scheduler.GetJobDetail(key, ct);
        if (detail is null) return NotFound(new { code = "JOB_NOT_FOUND" });
        var triggers = await ReadAllTriggersAsync(scheduler, ct);
        var related = await SummarizeTriggersAsync(scheduler, triggers.Where(value => value.JobKey == key), ct);
        return Ok(new
        {
            job = new QuartzJobSummary(key.Group, key.Name, TypeId(detail.JobType.Type), detail.Description, detail.Durable,
                detail.ConcurrentExecutionDisallowed, JobStatus(related.Select(value => Enum.TryParse<TriggerState>(value.State, out var state) ? state : TriggerState.None).ToArray()), related.Length),
            triggers = related
        });
    }

    /// <summary>
    /// 新建只使用预注册业务 Job 类型且不接受调用方 JobDataMap 的持久任务。
    /// </summary>
    /// <param name="command">
    /// 注册类型、任务名和手动分组。
    /// </param>
    /// <param name="ct">
    /// 请求取消令牌。
    /// </param>
    [HttpPost("jobs")]
    public async Task<IActionResult> CreateJob(QuartzJobCreateRequest command, CancellationToken ct)
    {
        if (!TryKey(command.Group, command.Name, out var key) || key.Group == QuartzJobCatalog.BuiltinGroup)
            return BadRequest(new { code = "INVALID_JOB_KEY", message = "任务名称或分组无效" });
        Type type;
        try { type = QuartzJobCatalog.Resolve(command.TypeId); }
        catch (ArgumentException) { return BadRequest(new { code = "UNREGISTERED_JOB_TYPE", message = "任务类型未注册" }); }
        var scheduler = await SchedulerAsync(ct);
        if (await scheduler.Exists(key, ct)) return Conflict(new { code = "JOB_ALREADY_EXISTS" });
        var detail = JobBuilder.Create().OfType(type).WithIdentity(key).WithDescription(command.TypeId).StoreDurably().Build();
        await scheduler.AddJob(detail, new AddJobOptions { Replace = false }, ct);
        return CreatedAtAction(nameof(Job), new { group = key.Group, name = key.Name }, new { group = key.Group, name = key.Name, typeId = command.TypeId });
    }

    /// <summary>
    /// 暂停指定任务的所有触发器。
    /// </summary>
    /// <param name="group">
    /// Quartz 任务分组。
    /// </param>
    /// <param name="name">
    /// Quartz 任务名称。
    /// </param>
    /// <param name="ct">
    /// 请求取消令牌。
    /// </param>
    [HttpPost("jobs/{group}/{name}/pause")]
    public async Task<IActionResult> PauseJob(string group, string name, CancellationToken ct)
    {
        var key = Key(group, name);
        var scheduler = await SchedulerAsync(ct);
        if (!await scheduler.Exists(key, ct)) return NotFound(new { code = "JOB_NOT_FOUND" });
        await scheduler.PauseJob(key, ct);
        return NoContent();
    }

    /// <summary>
    /// 恢复指定任务的所有触发器。
    /// </summary>
    /// <param name="group">
    /// Quartz 任务分组。
    /// </param>
    /// <param name="name">
    /// Quartz 任务名称。
    /// </param>
    /// <param name="ct">
    /// 请求取消令牌。
    /// </param>
    [HttpPost("jobs/{group}/{name}/resume")]
    public async Task<IActionResult> ResumeJob(string group, string name, CancellationToken ct)
    {
        var key = Key(group, name);
        var scheduler = await SchedulerAsync(ct);
        if (!await scheduler.Exists(key, ct)) return NotFound(new { code = "JOB_NOT_FOUND" });
        await scheduler.ResumeJob(key, ct);
        return NoContent();
    }

    /// <summary>
    /// 立即运行指定任务，调用方不能注入任意运行参数。
    /// </summary>
    /// <param name="group">
    /// Quartz 任务分组。
    /// </param>
    /// <param name="name">
    /// Quartz 任务名称。
    /// </param>
    /// <param name="ct">
    /// 请求取消令牌。
    /// </param>
    [HttpPost("jobs/{group}/{name}/trigger")]
    public async Task<IActionResult> TriggerJob(string group, string name, CancellationToken ct)
    {
        var key = Key(group, name);
        var scheduler = await SchedulerAsync(ct);
        if (!await scheduler.Exists(key, ct)) return NotFound(new { code = "JOB_NOT_FOUND" });
        await scheduler.TriggerJob(key, new JobDataMap(), ct);
        return Accepted(new { group = key.Group, name = key.Name });
    }

    /// <summary>
    /// 确认后删除任务；删除内置任务时记录持久禁用状态，避免启动时重建。
    /// </summary>
    /// <param name="group">
    /// Quartz 任务分组。
    /// </param>
    /// <param name="name">
    /// Quartz 任务名称。
    /// </param>
    /// <param name="confirmation">
    /// 管理员明确确认标记。
    /// </param>
    /// <param name="ct">
    /// 请求取消令牌。
    /// </param>
    [HttpDelete("jobs/{group}/{name}")]
    public async Task<IActionResult> DeleteJob(string group, string name, QuartzDeleteConfirmation confirmation, CancellationToken ct)
    {
        if (!confirmation.Confirm) return BadRequest(new { code = "CONFIRMATION_REQUIRED" });
        var key = Key(group, name);
        var scheduler = await SchedulerAsync(ct);
        if (!await scheduler.Exists(key, ct)) return NotFound(new { code = "JOB_NOT_FOUND" });
        if (QuartzJobCatalog.IsBuiltin(key)) await SetBuiltinDisabledAsync(key, true, ct);
        if (await scheduler.DeleteJob(key, ct)) return NoContent();
        if (QuartzJobCatalog.IsBuiltin(key)) await SetBuiltinDisabledAsync(key, false, ct);
        return Conflict(new { code = "JOB_DELETE_FAILED" });
    }

    /// <summary>
    /// 显式恢复被删除的内置扫描任务及其缺省五秒或十秒触发器。
    /// </summary>
    /// <param name="group">
    /// 内置任务分组。
    /// </param>
    /// <param name="name">
    /// 内置任务名称。
    /// </param>
    /// <param name="ct">
    /// 请求取消令牌。
    /// </param>
    [HttpPost("jobs/{group}/{name}/restore")]
    public async Task<IActionResult> RestoreBuiltinJob(string group, string name, CancellationToken ct)
    {
        var key = Key(group, name);
        if (!QuartzJobCatalog.IsBuiltin(key)) return BadRequest(new { code = "NOT_BUILTIN_JOB" });
        await SetBuiltinDisabledAsync(key, false, ct);
        var scheduler = await SchedulerAsync(ct);
        var entry = key.Name switch
        {
            "reliable-task-dispatch" => (TypeId: "reliable-task-dispatch", Seconds: 5),
            "survey-recovery" => (TypeId: "survey-recovery", Seconds: 10),
            _ => (TypeId: "auto-close", Seconds: 5)
        };
        var triggerKey = new TriggerKey(key.Name + "-interval", key.Group);
        if (!await scheduler.Exists(key, ct))
        {
            var job = JobBuilder.Create().OfType(QuartzJobCatalog.Resolve(entry.TypeId)).WithIdentity(key).WithDescription(entry.TypeId).StoreDurably().Build();
            var trigger = DefaultTrigger(triggerKey, job, entry.Seconds);
            await scheduler.ScheduleJob(job, trigger, cancellationToken: ct);
        }
        else if (!await scheduler.Exists(triggerKey, ct))
        {
            await scheduler.ScheduleTrigger(DefaultTrigger(triggerKey, key, entry.Seconds), TriggerConflict.Throw, ct);
        }
        return NoContent();
    }

    /// <summary>
    /// 查询 Cron 和 Simple Trigger 的安全计划摘要及可编辑计划详情。
    /// </summary>
    /// <param name="search">
    /// 可选触发器名、分组、任务名或状态筛选词。
    /// </param>
    /// <param name="status">
    /// 可选 Quartz 触发器状态。
    /// </param>
    /// <param name="ct">
    /// 请求取消令牌。
    /// </param>
    [HttpGet("triggers")]
    public async Task<IActionResult> Triggers([FromQuery] string? search, [FromQuery] string? status, CancellationToken ct)
    {
        TriggerState? stateFilter = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<TriggerState>(status.Trim(), true, out var parsed) || !Enum.IsDefined(parsed))
                return BadRequest(new { code = "INVALID_TRIGGER_STATUS" });
            stateFilter = parsed;
        }
        var scheduler = await SchedulerAsync(ct);
        var headers = await ReadAllTriggersAsync(scheduler, ct);
        var needle = search?.Trim();
        var summaries = await SummarizeTriggersAsync(scheduler, headers, ct);
        var items = summaries.Where(value => (stateFilter is null || string.Equals(value.State, stateFilter.Value.ToString(), StringComparison.Ordinal)) &&
            (string.IsNullOrEmpty(needle) ||
            string.Join(' ', value.Group, value.Name, value.JobGroup, value.JobName, value.State, value.Type, value.Schedule)
                .Contains(needle, StringComparison.OrdinalIgnoreCase)));
        return Ok(items.OrderBy(value => value.Group, StringComparer.Ordinal).ThenBy(value => value.Name, StringComparer.Ordinal));
    }

    /// <summary>
    /// 按固定触发器身份新增或修改一个经严格校验的调度计划。
    /// </summary>
    /// <param name="group">
    /// Quartz 触发器分组。
    /// </param>
    /// <param name="name">
    /// Quartz 触发器名称。
    /// </param>
    /// <param name="request">
    /// 关联 Job 和 Cron/Simple 计划定义。
    /// </param>
    /// <param name="ct">
    /// 请求取消令牌。
    /// </param>
    [HttpPut("triggers/{group}/{name}")]
    public async Task<IActionResult> SaveTrigger(string group, string name, QuartzTriggerRequest request, CancellationToken ct)
    {
        if (!TryTriggerKey(group, name, out var triggerKey) || !TryKey(request.JobGroup, request.JobName, out var jobKey))
            return BadRequest(new { code = "INVALID_TRIGGER_KEY" });
        var scheduler = await SchedulerAsync(ct);
        if (!await scheduler.Exists(jobKey, ct)) return BadRequest(new { code = "JOB_NOT_FOUND", message = "关联任务不存在" });
        var trigger = TryBuildTrigger(triggerKey, jobKey, request, out var error);
        if (trigger is null) return BadRequest(new { code = "INVALID_SCHEDULE", message = error });
        try
        {
            if (await scheduler.Exists(triggerKey, ct))
            {
                var next = await scheduler.RescheduleJob(triggerKey, trigger, ct);
                return next is null ? NotFound(new { code = "TRIGGER_NOT_FOUND" }) : Ok(await TriggerSummaryAsync(scheduler, triggerKey, ct));
            }
            await scheduler.ScheduleTrigger(trigger, TriggerConflict.Throw, ct);
            return Created($"/api/quartz/triggers/{Uri.EscapeDataString(triggerKey.Group)}/{Uri.EscapeDataString(triggerKey.Name)}", await TriggerSummaryAsync(scheduler, triggerKey, ct));
        }
        catch (SchedulerException)
        {
            return BadRequest(new { code = "SCHEDULE_REJECTED", message = "Quartz 拒绝了该计划" });
        }
    }

    /// <summary>
    /// 暂停指定触发器。
    /// </summary>
    /// <param name="group">
    /// Quartz 触发器分组。
    /// </param>
    /// <param name="name">
    /// Quartz 触发器名称。
    /// </param>
    /// <param name="ct">
    /// 请求取消令牌。
    /// </param>
    [HttpPost("triggers/{group}/{name}/pause")]
    public async Task<IActionResult> PauseTrigger(string group, string name, CancellationToken ct)
    {
        var scheduler = await SchedulerAsync(ct);
        var key = Key(group, name, trigger: true);
        if (!await scheduler.Exists(key, ct)) return NotFound(new { code = "TRIGGER_NOT_FOUND" });
        await scheduler.PauseTrigger(key, ct);
        return NoContent();
    }

    /// <summary>
    /// 恢复指定触发器。
    /// </summary>
    /// <param name="group">
    /// Quartz 触发器分组。
    /// </param>
    /// <param name="name">
    /// Quartz 触发器名称。
    /// </param>
    /// <param name="ct">
    /// 请求取消令牌。
    /// </param>
    [HttpPost("triggers/{group}/{name}/resume")]
    public async Task<IActionResult> ResumeTrigger(string group, string name, CancellationToken ct)
    {
        var scheduler = await SchedulerAsync(ct);
        var key = Key(group, name, trigger: true);
        if (!await scheduler.Exists(key, ct)) return NotFound(new { code = "TRIGGER_NOT_FOUND" });
        await scheduler.ResumeTrigger(key, ct);
        return NoContent();
    }

    /// <summary>
    /// 确认后删除指定调度触发器。
    /// </summary>
    /// <param name="group">
    /// Quartz 触发器分组。
    /// </param>
    /// <param name="name">
    /// Quartz 触发器名称。
    /// </param>
    /// <param name="confirmation">
    /// 管理员明确确认标记。
    /// </param>
    /// <param name="ct">
    /// 请求取消令牌。
    /// </param>
    [HttpDelete("triggers/{group}/{name}")]
    public async Task<IActionResult> DeleteTrigger(string group, string name, QuartzDeleteConfirmation confirmation, CancellationToken ct)
    {
        if (!confirmation.Confirm) return BadRequest(new { code = "CONFIRMATION_REQUIRED" });
        var scheduler = await SchedulerAsync(ct);
        var key = Key(group, name, trigger: true);
        if (!await scheduler.Exists(key, ct)) return NotFound(new { code = "TRIGGER_NOT_FOUND" });
        return await scheduler.UnscheduleJob(key, ct) ? NoContent() : Conflict(new { code = "TRIGGER_DELETE_FAILED" });
    }

    /// <summary>
    /// 查询 Quartz 中登记的所有排除日历。
    /// </summary>
    /// <param name="ct">
    /// 请求取消令牌。
    /// </param>
    [HttpGet("calendars")]
    public async Task<IActionResult> Calendars(CancellationToken ct)
    {
        var scheduler = await SchedulerAsync(ct);
        var names = await scheduler.QueryCalendarNames(new CalendarQuery { Skip = 0, Take = 500 }, ct);
        var items = new List<QuartzCalendarSummary>(names.Items.Count);
        foreach (var name in names.Items)
        {
            var calendar = await scheduler.GetCalendar(name, ct);
            if (calendar is not null) items.Add(CalendarSummary(name, calendar));
        }
        return Ok(items.OrderBy(value => value.Name, StringComparer.Ordinal));
    }

    /// <summary>
    /// 新建一个时区明确、日期范围有限的节假日排除日历。
    /// </summary>
    /// <param name="name">
    /// 新日历名称。
    /// </param>
    /// <param name="request">
    /// 时区和排除日期。
    /// </param>
    /// <param name="ct">
    /// 请求取消令牌。
    /// </param>
    [HttpPost("calendars/{name}")]
    public async Task<IActionResult> CreateCalendar(string name, QuartzCalendarRequest request, CancellationToken ct)
    {
        if (!ValidKeyPart(name)) return BadRequest(new { code = "INVALID_CALENDAR_NAME" });
        var calendar = BuildCalendar(request, out var error);
        if (calendar is null) return BadRequest(new { code = "INVALID_CALENDAR", message = error });
        var scheduler = await SchedulerAsync(ct);
        if (await scheduler.GetCalendar(name, ct) is not null) return Conflict(new { code = "CALENDAR_ALREADY_EXISTS" });
        await scheduler.AddCalendar(name, calendar, new AddCalendarOptions { Replace = false, UpdateTriggers = false }, ct);
        return Created($"/api/quartz/calendars/{Uri.EscapeDataString(name)}", CalendarSummary(name, calendar));
    }

    /// <summary>
    /// 修改节假日排除日历并更新引用该日历的触发器。
    /// </summary>
    /// <param name="name">
    /// 已有日历名称。
    /// </param>
    /// <param name="request">
    /// 新时区及排除日期。
    /// </param>
    /// <param name="ct">
    /// 请求取消令牌。
    /// </param>
    [HttpPut("calendars/{name}")]
    public async Task<IActionResult> UpdateCalendar(string name, QuartzCalendarRequest request, CancellationToken ct)
    {
        var scheduler = await SchedulerAsync(ct);
        var previous = await scheduler.GetCalendar(name, ct);
        if (previous is null) return NotFound(new { code = "CALENDAR_NOT_FOUND" });
        if (previous is not HolidayCalendar) return BadRequest(new { code = "UNSUPPORTED_CALENDAR_TYPE" });
        var calendar = BuildCalendar(request, out var error);
        if (calendar is null) return BadRequest(new { code = "INVALID_CALENDAR", message = error });
        await scheduler.AddCalendar(name, calendar, new AddCalendarOptions { Replace = true, UpdateTriggers = true }, ct);
        return Ok(CalendarSummary(name, calendar));
    }

    /// <summary>
    /// 确认后删除日历；仍被触发器引用时返回冲突并保留计划。
    /// </summary>
    /// <param name="name">
    /// 日历名称。
    /// </param>
    /// <param name="confirmation">
    /// 管理员明确确认标记。
    /// </param>
    /// <param name="ct">
    /// 请求取消令牌。
    /// </param>
    [HttpDelete("calendars/{name}")]
    public async Task<IActionResult> DeleteCalendar(string name, QuartzDeleteConfirmation confirmation, CancellationToken ct)
    {
        if (!confirmation.Confirm) return BadRequest(new { code = "CONFIRMATION_REQUIRED" });
        var scheduler = await SchedulerAsync(ct);
        if (await scheduler.GetCalendar(name, ct) is null) return NotFound(new { code = "CALENDAR_NOT_FOUND" });
        try { return await scheduler.DeleteCalendar(name, ct) ? NoContent() : Conflict(new { code = "CALENDAR_DELETE_FAILED" }); }
        catch (SchedulerException) { return Conflict(new { code = "CALENDAR_IN_USE", message = "仍有触发器引用此日历" }); }
    }

    /// <summary>
    /// 查询正在运行的 Job，不返回任务参数或业务载荷。
    /// </summary>
    /// <param name="ct">
    /// 请求取消令牌。
    /// </param>
    [HttpGet("running")]
    public async Task<IActionResult> Running(CancellationToken ct)
    {
        var result = await (await SchedulerAsync(ct)).QueryFireInstances(new FireInstanceQuery { State = FireInstanceState.Executing, Take = 500 }, ct);
        return Ok(result.Items.Where(value => value.JobKey is not null).Select(value => new QuartzRunningJob(value.FireInstanceId, value.JobKey!.Group, value.JobKey.Name,
            value.TriggerKey.Group, value.TriggerKey.Name, value.FireTimeUtc)));
    }

    /// <summary>
    /// 按任务、触发器或终态搜索并分页读取脱敏执行历史。
    /// </summary>
    /// <param name="search">
    /// 可选的历史摘要搜索词。
    /// </param>
    /// <param name="page">
    /// 从一开始计数的页码。
    /// </param>
    /// <param name="pageSize">
    /// 每页记录数，最大一百。
    /// </param>
    /// <param name="ct">
    /// 请求取消令牌。
    /// </param>
    [HttpGet("history")]
    public async Task<IActionResult> History([FromQuery] string? search, [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25, CancellationToken ct = default)
    {
        if (page is < 1 or > 1_000_000 || pageSize is < 1 or > 100) return BadRequest(new { code = "INVALID_PAGE" });
        var result = await history.ReadAsync(search, page, pageSize, ct);
        return Ok(new { items = result.Items, total = result.Total, page, pageSize });
    }

    /// <summary>
    /// 在白名单 Owner 请求中取得持久 Scheduler。
    /// </summary>
    private async Task<IScheduler> SchedulerAsync(CancellationToken ct) => await services.GetRequiredService<ISchedulerFactory>().GetScheduler(ct);

    /// <summary>
    /// 分页读取任务定义键。
    /// </summary>
    private static async Task<List<JobHeader>> ReadAllJobsAsync(IScheduler scheduler, CancellationToken ct)
    {
        var items = new List<JobHeader>();
        for (var skip = 0; skip < 20_000;)
        {
            var page = await scheduler.QueryJobs(new JobQuery { Skip = skip, Take = 200 }, ct);
            items.AddRange(page.Items);
            skip += page.Items.Count;
            if (!page.HasMore) break;
        }
        return items;
    }

    /// <summary>
    /// 分页读取触发器定义键和状态。
    /// </summary>
    private static async Task<List<TriggerHeader>> ReadAllTriggersAsync(IScheduler scheduler, CancellationToken ct)
    {
        var items = new List<TriggerHeader>();
        for (var skip = 0; skip < 20_000;)
        {
            var page = await scheduler.QueryTriggers(new TriggerQuery { Skip = skip, Take = 200 }, ct);
            items.AddRange(page.Items);
            skip += page.Items.Count;
            if (!page.HasMore) break;
        }
        return items;
    }

    /// <summary>
    /// 只向 Dashboard 暴露目录登记的稳定任务类型标识。
    /// </summary>
    private static string TypeId(Type type) => QuartzJobCatalog.Types.FirstOrDefault(value => value.Value == type).Key ?? "unknown";

    private static readonly string[] JobStatuses = ["ACTIVE", "PAUSED", "COMPLETE", "ERROR", "BLOCKED", "MIXED", "UNSCHEDULED", "DISABLED"];

    /// <summary>
    /// 根据一个任务关联的触发器状态生成稳定的 Dashboard 筛选状态。
    /// </summary>
    /// <param name="states">
    /// Quartz 返回的关联触发器状态集合。
    /// </param>
    /// <returns>
    /// 可供管理页面筛选和显示的状态标识。
    /// </returns>
    private static string JobStatus(IReadOnlyCollection<TriggerState> states)
    {
        if (states.Count == 0) return "UNSCHEDULED";
        var distinct = states.Where(state => state != TriggerState.Complete).Distinct().ToArray();
        if (distinct.Length == 0) return "COMPLETE";
        if (distinct.Length > 1) return "MIXED";
        return distinct[0] switch
        {
            TriggerState.Normal => "ACTIVE",
            TriggerState.Paused => "PAUSED",
            TriggerState.Complete => "COMPLETE",
            TriggerState.Error => "ERROR",
            TriggerState.Blocked => "BLOCKED",
            _ => "UNSCHEDULED"
        };
    }

    /// <summary>
    /// 为触发器定义读取已持久化的完整计划摘要。
    /// </summary>
    private static async Task<QuartzTriggerSummary[]> SummarizeTriggersAsync(IScheduler scheduler, IEnumerable<TriggerHeader> headers, CancellationToken ct)
    {
        var items = new List<QuartzTriggerSummary>();
        foreach (var header in headers)
        {
            var trigger = await scheduler.GetTrigger(header.Key, ct);
            if (trigger is not null) items.Add(TriggerSummary(trigger, await scheduler.GetTriggerState(header.Key, ct)));
        }
        return items.ToArray();
    }

    /// <summary>
    /// 读取单个 Cron 或 Simple 触发器的安全计划描述。
    /// </summary>
    private async Task<QuartzTriggerSummary?> TriggerSummaryAsync(IScheduler scheduler, TriggerKey key, CancellationToken ct)
    {
        var trigger = await scheduler.GetTrigger(key, ct);
        return trigger is null ? null : TriggerSummary(trigger, await scheduler.GetTriggerState(key, ct));
    }

    /// <summary>
    /// 将触发器和状态映射为不含 JobDataMap 的安全摘要。
    /// </summary>
    private static QuartzTriggerSummary TriggerSummary(ITrigger trigger, TriggerState state)
    {
        (string type, string? zone, string misfire, string schedule, int? intervalSeconds, int? repeatCount) = trigger switch
        {
            ICronTrigger cron => ("cron", (string?)cron.TimeZone.Id, CronMisfirePolicy(cron), cron.CronExpressionString ?? "", (int?)null, (int?)null),
            ISimpleTrigger simple => ("simple", (string?)null, SimpleMisfirePolicy(simple),
                $"{simple.RepeatInterval.TotalSeconds:0} seconds / {simple.RepeatCount} repeats",
                checked((int)simple.RepeatInterval.TotalSeconds), simple.RepeatCount),
            _ => ("unsupported", (string?)null, trigger.MisfireInstructionCode.ToString(CultureInfo.InvariantCulture), "unsupported", (int?)null, (int?)null)
        };
        return new QuartzTriggerSummary(trigger.Key.Group, trigger.Key.Name, trigger.JobKey.Group, trigger.JobKey.Name,
            type, state.ToString(), trigger.NextFireTimeUtc, trigger.PreviousFireTimeUtc, trigger.StartTimeUtc,
            trigger.EndTimeUtc, zone, misfire, trigger.CalendarName, schedule, intervalSeconds, repeatCount);
    }

    /// <summary>
    /// 将 Quartz Cron misfire 指令映射为 Dashboard 可回填的稳定标识。
    /// </summary>
    private static string CronMisfirePolicy(ICronTrigger trigger) => trigger.MisfireInstruction switch
    {
        CronTriggerMisfireInstruction.DoNothing => "DoNothing",
        CronTriggerMisfireInstruction.FireAndProceed => "FireAndProceed",
        CronTriggerMisfireInstruction.IgnoreMisfires => "IgnoreMisfires",
        _ => "DoNothing"
    };

    /// <summary>
    /// 将 Quartz Simple misfire 指令映射为 Dashboard 可回填的稳定标识。
    /// </summary>
    private static string SimpleMisfirePolicy(ISimpleTrigger trigger) => trigger.MisfireInstruction switch
    {
        SimpleTriggerMisfireInstruction.NowWithRemainingCount => "NowWithRemainingCount",
        SimpleTriggerMisfireInstruction.NextWithRemainingCount => "NextWithRemainingCount",
        SimpleTriggerMisfireInstruction.IgnoreMisfires => "IgnoreMisfires",
        _ => "NextWithRemainingCount"
    };

    /// <summary>
    /// 创建缺省扫描周期，并跳过停机期间已经错过的轮次。
    /// </summary>
    private static ITrigger DefaultTrigger(TriggerKey key, IJobDetail job, int seconds) => TriggerBuilder.Create()
        .WithIdentity(key).ForJob(job).StartNow().WithSchedule(SimpleScheduleBuilder.Create().WithInterval(TimeSpan.FromSeconds(seconds))
            .RepeatForever().WithMisfireInstruction(SimpleTriggerMisfireInstruction.NextWithRemainingCount)).Build();

    /// <summary>
    /// 为现有内置任务创建缺失的默认触发器。
    /// </summary>
    private static ITrigger DefaultTrigger(TriggerKey key, JobKey job, int seconds) => TriggerBuilder.Create()
        .WithIdentity(key).ForJob(job).StartNow().WithSchedule(SimpleScheduleBuilder.Create().WithInterval(TimeSpan.FromSeconds(seconds))
            .RepeatForever().WithMisfireInstruction(SimpleTriggerMisfireInstruction.NextWithRemainingCount)).Build();

    /// <summary>
    /// 验证名称后构造 Quartz JobKey。
    /// </summary>
    private static JobKey Key(string group, string name) => TryKey(group, name, out var key) ? key : throw new ArgumentException("Quartz 键格式无效");

    /// <summary>
    /// 验证名称后构造 Quartz TriggerKey。
    /// </summary>
    private static TriggerKey Key(string group, string name, bool trigger) =>
        trigger && ValidKeyPart(group) && ValidKeyPart(name) ? new TriggerKey(name, group) : throw new ArgumentException("Quartz 触发器键格式无效");

    /// <summary>
    /// 校验任务名和分组并输出任务键。
    /// </summary>
    private static bool TryKey(string? group, string? name, out JobKey key)
    {
        key = default!;
        if (!ValidKeyPart(group) || !ValidKeyPart(name)) return false;
        key = new JobKey(name!, group!);
        return true;
    }

    /// <summary>
    /// 校验触发器分组及名称并生成 Quartz TriggerKey。
    /// </summary>
    private static bool TryTriggerKey(string? group, string? name, out TriggerKey key)
    {
        key = default!;
        if (!ValidKeyPart(group) || !ValidKeyPart(name)) return false;
        key = new TriggerKey(name!, group!);
        return true;
    }

    /// <summary>
    /// 限制 Quartz 名称字符、长度和 URL 路径分隔符。
    /// </summary>
    private static bool ValidKeyPart(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 150 &&
        Regex.IsMatch(value, "^[A-Za-z0-9][A-Za-z0-9_.-]*$", RegexOptions.CultureInvariant);

    /// <summary>
    /// 校验 Cron/Simple 的表达式、时区、重复范围及 misfire 策略。
    /// </summary>
    private static ITrigger? TryBuildTrigger(TriggerKey key, JobKey job, QuartzTriggerRequest request, out string? error)
    {
        error = null;
        var start = request.StartAt ?? DateTimeOffset.UtcNow;
        if (request.EndAt is not null && request.EndAt <= start) { error = "结束时间必须晚于开始时间"; return null; }
        if (request.CalendarName is not null && !ValidKeyPart(request.CalendarName)) { error = "排除日历名称无效"; return null; }
        var builder = TriggerBuilder.Create().WithIdentity(key).ForJob(job).StartAt(start);
        if (request.EndAt is not null) builder.EndAt(request.EndAt.Value);
        if (!string.IsNullOrWhiteSpace(request.CalendarName)) builder.WithCalendarName(request.CalendarName);
        if (string.Equals(request.ScheduleType, "cron", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(request.CronExpression) || !CronExpression.TryParse(request.CronExpression, out _))
            { error = "Cron 表达式无效"; return null; }
            if (string.IsNullOrWhiteSpace(request.TimeZoneId)) { error = "Cron 必须选择时区"; return null; }
            TimeZoneInfo zone;
            try { zone = TimeZoneInfo.FindSystemTimeZoneById(request.TimeZoneId); }
            catch (TimeZoneNotFoundException) { error = "时区不存在"; return null; }
            catch (InvalidTimeZoneException) { error = "时区配置无效"; return null; }
            var schedule = CronScheduleBuilder.Create(request.CronExpression).InTimeZone(zone);
            schedule = request.MisfirePolicy switch
            {
                "FireAndProceed" => schedule.WithMisfireInstruction(CronTriggerMisfireInstruction.FireAndProceed),
                "DoNothing" => schedule.WithMisfireInstruction(CronTriggerMisfireInstruction.DoNothing),
                "IgnoreMisfires" => schedule.WithMisfireInstruction(CronTriggerMisfireInstruction.IgnoreMisfires),
                _ => null!
            };
            if (schedule is null) { error = "Cron misfire 策略无效"; return null; }
            return builder.WithSchedule(schedule).Build();
        }
        if (string.Equals(request.ScheduleType, "simple", StringComparison.OrdinalIgnoreCase))
        {
            if (request.RepeatIntervalSeconds is not (>= 1 and <= 31_536_000)) { error = "Simple 间隔必须为一秒至 365 天"; return null; }
            if (request.RepeatCount is not (>= 0 and <= 1_000_000)) { error = "Simple 重复次数必须为 0 至 1000000"; return null; }
            var schedule = SimpleScheduleBuilder.Create().WithInterval(TimeSpan.FromSeconds(request.RepeatIntervalSeconds.Value))
                .WithRepeatCount(request.RepeatCount.Value);
            schedule = request.MisfirePolicy switch
            {
                "NowWithRemainingCount" => schedule.WithMisfireInstruction(SimpleTriggerMisfireInstruction.NowWithRemainingCount),
                "NextWithRemainingCount" => schedule.WithMisfireInstruction(SimpleTriggerMisfireInstruction.NextWithRemainingCount),
                "IgnoreMisfires" => schedule.WithMisfireInstruction(SimpleTriggerMisfireInstruction.IgnoreMisfires),
                _ => null!
            };
            if (schedule is null) { error = "Simple misfire 策略无效"; return null; }
            return builder.WithSchedule(schedule).Build();
        }
        error = "计划类型只能为 Cron 或 Simple";
        return null;
    }

    /// <summary>
    /// 校验日期范围并创建时区明确的节假日排除 Calendar。
    /// </summary>
    private static HolidayCalendar? BuildCalendar(QuartzCalendarRequest request, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(request.TimeZoneId)) { error = "日历必须选择时区"; return null; }
        TimeZoneInfo zone;
        try { zone = TimeZoneInfo.FindSystemTimeZoneById(request.TimeZoneId); }
        catch (TimeZoneNotFoundException) { error = "时区不存在"; return null; }
        catch (InvalidTimeZoneException) { error = "时区配置无效"; return null; }
        if (request.ExcludedDates is null || request.ExcludedDates.Length > 1000) { error = "排除日期不得超过一千项"; return null; }
        var calendar = new HolidayCalendar { TimeZone = zone };
        foreach (var value in request.ExcludedDates.Distinct(StringComparer.Ordinal))
        {
            if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            { error = "排除日期必须使用 YYYY-MM-DD 格式"; return null; }
            calendar.AddExcludedDay(date);
        }
        return calendar;
    }

    /// <summary>
    /// 映射节假日日期与时区；其它 Quartz Calendar 类型只返回名称和说明。
    /// </summary>
    private static QuartzCalendarSummary CalendarSummary(string name, ICalendar calendar) => calendar is HolidayCalendar holiday
        ? new QuartzCalendarSummary(name, "holiday", holiday.TimeZone.Id,
            holiday.DaysExcluded.Order().Select(date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ToArray(), calendar.Description)
        : new QuartzCalendarSummary(name, "other", null, [], calendar.Description);

    /// <summary>
    /// 持久设置或清除内置 Job 删除后的禁用标记。
    /// </summary>
    private async Task SetBuiltinDisabledAsync(JobKey key, bool disabled, CancellationToken ct)
    {
        await using var connection = new Microsoft.Data.Sqlite.SqliteConnection(store.ConnectionString());
        await connection.OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = disabled
            ? "INSERT INTO cs_quartz_disabled_builtin_jobs(job_group,job_name,disabled_at_utc) VALUES($group,$name,$now) ON CONFLICT(job_group,job_name) DO UPDATE SET disabled_at_utc=excluded.disabled_at_utc"
            : "DELETE FROM cs_quartz_disabled_builtin_jobs WHERE job_group=$group AND job_name=$name";
        command.Parameters.AddWithValue("$group", key.Group);
        command.Parameters.AddWithValue("$name", key.Name);
        if (disabled) command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(ct);
    }
}
