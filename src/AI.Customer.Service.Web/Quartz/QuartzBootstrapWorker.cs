using Microsoft.Data.Sqlite;
using Quartz;

namespace AI.Customer.Service.Web.Quartz;

/// <summary>
/// 首次安装时注册缺失的三个业务扫描任务，不覆盖管理员已保存的调度计划。
/// </summary>
public sealed class QuartzBootstrapWorker(ISchedulerFactory factory, QuartzStoreInitializer store,
    ILogger<QuartzBootstrapWorker> logger) : IHostedService
{
    private static readonly (string TypeId, string Name, int Seconds)[] Defaults =
    [
        ("reliable-task-dispatch", "reliable-task-dispatch", 5),
        ("survey-recovery", "survey-recovery", 10),
        ("auto-close", "auto-close", 5)
    ];

    /// <summary>
    /// 按持久禁用记录和已有 JobKey/TriggerKey 安全补齐默认调度。
    /// </summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var scheduler = await factory.GetScheduler(cancellationToken);
        foreach (var entry in Defaults)
        {
            var jobKey = new JobKey(entry.Name, QuartzJobCatalog.BuiltinGroup);
            if (await IsDisabledAsync(jobKey, cancellationToken))
            {
                if (await scheduler.Exists(jobKey, cancellationToken)) await scheduler.DeleteJob(jobKey, cancellationToken);
                continue;
            }
            var triggerKey = new TriggerKey(entry.Name + "-interval", QuartzJobCatalog.BuiltinGroup);
            if (!await scheduler.Exists(jobKey, cancellationToken))
            {
                var type = QuartzJobCatalog.Resolve(entry.TypeId);
                var job = JobBuilder.Create().OfType(type).WithIdentity(jobKey).WithDescription(entry.TypeId).StoreDurably().Build();
                var trigger = TriggerBuilder.Create().WithIdentity(triggerKey).ForJob(job).StartAt(DateTimeOffset.UtcNow)
                    .WithSchedule(SimpleScheduleBuilder.Create().WithInterval(TimeSpan.FromSeconds(entry.Seconds)).RepeatForever()
                        .WithMisfireInstruction(SimpleTriggerMisfireInstruction.NextWithRemainingCount)).Build();
                await scheduler.ScheduleJob(job, trigger, cancellationToken: cancellationToken);
                logger.LogInformation("Quartz 已注册默认扫描任务 Job={JobKey}", jobKey);
                continue;
            }
            if (await scheduler.Exists(triggerKey, cancellationToken)) continue;
            var existingTrigger = TriggerBuilder.Create().WithIdentity(triggerKey).ForJob(jobKey).StartAt(DateTimeOffset.UtcNow)
                .WithSchedule(SimpleScheduleBuilder.Create().WithInterval(TimeSpan.FromSeconds(entry.Seconds)).RepeatForever()
                    .WithMisfireInstruction(SimpleTriggerMisfireInstruction.NextWithRemainingCount)).Build();
            await scheduler.ScheduleTrigger(existingTrigger, TriggerConflict.Throw, cancellationToken);
        }
    }

    /// <summary>
    /// Quartz HostedService 在应用停止时负责停止并释放 Scheduler。
    /// </summary>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// 检查被 Dashboard 删除的内置任务是否已持久禁用。
    /// </summary>
    private async Task<bool> IsDisabledAsync(JobKey key, CancellationToken ct)
    {
        await using var connection = new SqliteConnection(store.ConnectionString());
        await connection.OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM cs_quartz_disabled_builtin_jobs WHERE job_group=$group AND job_name=$name LIMIT 1";
        command.Parameters.AddWithValue("$group", key.Group);
        command.Parameters.AddWithValue("$name", key.Name);
        return await command.ExecuteScalarAsync(ct) is not null;
    }
}
