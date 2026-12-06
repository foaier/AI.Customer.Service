using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Quartz;
using Quartz.Extensibility;

namespace AI.Customer.Service.Web.Quartz;

/// <summary>
/// 以独立 SQLite 表记录 Job 执行生命周期，错误字段只保存异常类型名。
/// </summary>
/// <param name="store">
/// Quartz 本地数据库连接配置。
/// </param>
/// <param name="logger">
/// 不输出异常正文和任务参数的日志记录器。
/// </param>
public sealed class QuartzExecutionHistoryListener(QuartzStoreInitializer store, ILogger<QuartzExecutionHistoryListener> logger) : IJobListener
{
    private readonly ConcurrentDictionary<string, (string RunId, long StartedTimestamp)> running = new(StringComparer.Ordinal);

    /// <summary>
    /// 获取历史记录监听器的固定名称。
    /// </summary>
    public string Name => "CustomerServiceExecutionHistory";

    /// <summary>
    /// 在任务执行前记录 RUNNING 状态和脱敏任务键。
    /// </summary>
    public async ValueTask JobToBeExecuted(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        var runId = Guid.NewGuid().ToString("N");
        running[context.FireInstanceId] = (runId, Stopwatch.GetTimestamp());
        try
        {
            await using var connection = new SqliteConnection(store.ConnectionString());
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO cs_quartz_run_history(run_id,fire_instance_id,job_group,job_name,trigger_group,trigger_name,started_at_utc,state)
                VALUES($run,$fire,$jobGroup,$job,$triggerGroup,$trigger,$started,'RUNNING')
                """;
            command.Parameters.AddWithValue("$run", runId);
            command.Parameters.AddWithValue("$fire", context.FireInstanceId);
            command.Parameters.AddWithValue("$jobGroup", context.JobDetail.Key.Group);
            command.Parameters.AddWithValue("$job", context.JobDetail.Key.Name);
            command.Parameters.AddWithValue("$triggerGroup", context.Trigger.Key.Group);
            command.Parameters.AddWithValue("$trigger", context.Trigger.Key.Name);
            command.Parameters.AddWithValue("$started", DateTimeOffset.UtcNow.ToString("O"));
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogError("Quartz 开始历史写入失败 Failure={Failure}", error.GetType().Name);
        }
    }

    /// <summary>
    /// 将执行前被否决的任务写入终态历史。
    /// </summary>
    public async ValueTask JobExecutionVetoed(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        try
        {
            await using var connection = new SqliteConnection(store.ConnectionString());
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT OR REPLACE INTO cs_quartz_run_history(run_id,fire_instance_id,job_group,job_name,trigger_group,trigger_name,started_at_utc,finished_at_utc,duration_ms,state)
                VALUES($run,$fire,$jobGroup,$job,$triggerGroup,$trigger,$started,$finished,0,'VETOED')
                """;
            command.Parameters.AddWithValue("$run", Guid.NewGuid().ToString("N"));
            command.Parameters.AddWithValue("$fire", context.FireInstanceId);
            command.Parameters.AddWithValue("$jobGroup", context.JobDetail.Key.Group);
            command.Parameters.AddWithValue("$job", context.JobDetail.Key.Name);
            command.Parameters.AddWithValue("$triggerGroup", context.Trigger.Key.Group);
            command.Parameters.AddWithValue("$trigger", context.Trigger.Key.Name);
            command.Parameters.AddWithValue("$started", now.ToString("O"));
            command.Parameters.AddWithValue("$finished", now.ToString("O"));
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogError("Quartz 否决历史写入失败 Failure={Failure}", error.GetType().Name);
        }
    }

    /// <summary>
    /// 写入任务终态、耗时和已脱敏的异常类型。
    /// </summary>
    public async ValueTask JobWasExecuted(IJobExecutionContext context, JobExecutionException? jobException,
        CancellationToken cancellationToken = default)
    {
        var finished = DateTimeOffset.UtcNow;
        var duration = running.TryRemove(context.FireInstanceId, out var start)
            ? (long)Stopwatch.GetElapsedTime(start.StartedTimestamp).TotalMilliseconds
            : 0L;
        try
        {
            await using var connection = new SqliteConnection(store.ConnectionString());
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                UPDATE cs_quartz_run_history
                SET finished_at_utc=$finished,duration_ms=$duration,state=$state,error_type=$error
                WHERE fire_instance_id=$fire
                """;
            command.Parameters.AddWithValue("$finished", finished.ToString("O"));
            command.Parameters.AddWithValue("$duration", duration);
            command.Parameters.AddWithValue("$state", jobException is null ? "SUCCEEDED" : "FAILED");
            command.Parameters.AddWithValue("$error", jobException is null ? DBNull.Value : (object)RootCause(jobException).GetType().Name);
            command.Parameters.AddWithValue("$fire", context.FireInstanceId);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogError("Quartz 结束历史写入失败 Failure={Failure}", error.GetType().Name);
        }
    }

    /// <summary>
    /// 接收任务进度通知但不保存可能包含敏感业务数据的载荷。
    /// </summary>
    public ValueTask JobProgressChanged(IJobExecutionContext context, FireInstanceProgress progress, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

    /// <summary>
    /// 去除 Quartz 包装异常，仅保留最内层异常类型供管理员定位执行失败。
    /// </summary>
    private static Exception RootCause(Exception error)
    {
        while (error.InnerException is not null) error = error.InnerException;
        return error;
    }
}
