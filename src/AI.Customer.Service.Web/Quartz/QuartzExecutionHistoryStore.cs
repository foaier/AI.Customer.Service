using Microsoft.Data.Sqlite;

namespace AI.Customer.Service.Web.Quartz;

/// <summary>
/// 以分页方式读取 Quartz 本地执行历史，不返回任务参数和异常消息。
/// </summary>
public sealed class QuartzExecutionHistoryStore(QuartzStoreInitializer store)
{
    /// <summary>
    /// 查询匹配过滤词的执行记录及总数。
    /// </summary>
    /// <param name="search">
    /// 可选的任务、触发器或终态过滤词。
    /// </param>
    /// <param name="page">
    /// 从一开始计数的页码。
    /// </param>
    /// <param name="pageSize">
    /// 本页最大记录数。
    /// </param>
    /// <param name="ct">
    /// 数据库查询取消令牌。
    /// </param>
    /// <returns>
    /// 当前页记录及匹配记录总数。
    /// </returns>
    public async Task<(IReadOnlyList<QuartzExecutionRecord> Items, int Total)> ReadAsync(string? search, int page, int pageSize, CancellationToken ct)
    {
        await using var connection = new SqliteConnection(store.ConnectionString());
        await connection.OpenAsync(ct);
        var filter = string.IsNullOrWhiteSpace(search) ? null : "%" + search.Trim() + "%";
        await using var count = connection.CreateCommand();
        count.CommandText = """
            SELECT COUNT(*) FROM cs_quartz_run_history
            WHERE $search IS NULL OR job_group LIKE $search OR job_name LIKE $search OR trigger_group LIKE $search OR trigger_name LIKE $search OR state LIKE $search
            """;
        count.Parameters.AddWithValue("$search", filter is null ? DBNull.Value : filter);
        var total = Convert.ToInt32(await count.ExecuteScalarAsync(ct), System.Globalization.CultureInfo.InvariantCulture);

        await using var query = connection.CreateCommand();
        query.CommandText = """
            SELECT run_id,job_group,job_name,trigger_group,trigger_name,started_at_utc,finished_at_utc,duration_ms,state,error_type
            FROM cs_quartz_run_history
            WHERE $search IS NULL OR job_group LIKE $search OR job_name LIKE $search OR trigger_group LIKE $search OR trigger_name LIKE $search OR state LIKE $search
            ORDER BY started_at_utc DESC,run_id DESC LIMIT $limit OFFSET $offset
            """;
        query.Parameters.AddWithValue("$search", filter is null ? DBNull.Value : filter);
        query.Parameters.AddWithValue("$limit", pageSize);
        query.Parameters.AddWithValue("$offset", (page - 1) * pageSize);
        var items = new List<QuartzExecutionRecord>();
        await using var reader = await query.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            items.Add(new QuartzExecutionRecord(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                reader.GetString(4), DateTimeOffset.Parse(reader.GetString(5), System.Globalization.CultureInfo.InvariantCulture),
                reader.IsDBNull(6) ? null : DateTimeOffset.Parse(reader.GetString(6), System.Globalization.CultureInfo.InvariantCulture),
                reader.IsDBNull(7) ? null : reader.GetInt64(7), reader.GetString(8), reader.IsDBNull(9) ? null : reader.GetString(9)));
        }
        return (items, total);
    }
}

/// <summary>
/// 可安全呈现在 Dashboard 的脱敏执行记录。
/// </summary>
/// <param name="RunId">
/// 本次执行历史标识。
/// </param>
/// <param name="JobGroup">
/// Quartz 任务分组。
/// </param>
/// <param name="JobName">
/// Quartz 任务名称。
/// </param>
/// <param name="TriggerGroup">
/// Quartz 触发器分组。
/// </param>
/// <param name="TriggerName">
/// Quartz 触发器名称。
/// </param>
/// <param name="StartedAt">
/// 任务开始时刻。
/// </param>
/// <param name="FinishedAt">
/// 任务完成时刻，运行中为空。
/// </param>
/// <param name="DurationMilliseconds">
/// 已完成任务耗时毫秒。
/// </param>
/// <param name="State">
/// 任务执行终态或 RUNNING。
/// </param>
/// <param name="ErrorType">
/// 脱敏异常类型名，不包含异常消息。
/// </param>
public sealed record QuartzExecutionRecord(string RunId, string JobGroup, string JobName, string TriggerGroup, string TriggerName,
    DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, long? DurationMilliseconds, string State, string? ErrorType);
