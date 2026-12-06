using System.Reflection;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace AI.Customer.Service.Web.Quartz;

/// <summary>
/// 事务性初始化与验证 Quartz.NET 4.9.2 官方 SQLite JobStore 结构。
/// </summary>
public sealed class QuartzStoreInitializer(QuartzOwnerLease lease, IOptions<QuartzOwnerOptions> options, ILogger<QuartzStoreInitializer> logger)
{
    private const int CurrentSchemaVersion = 1;
    private const string QuartzSchemaResource = "AI.Customer.Service.Web.Quartz.Schema.tables_sqlite.sql";

    /// <summary>
    /// 首次创建 JobStore 与本地管理表，恢复进程中断记录并执行历史保留清理。
    /// </summary>
    /// <param name="ct">
    /// 启动取消令牌。
    /// </param>
    public async Task InitializeAsync(CancellationToken ct)
    {
        await using var connection = new SqliteConnection(ConnectionString());
        await connection.OpenAsync(ct);
        await using (var pragmas = connection.CreateCommand())
        {
            pragmas.CommandText = "PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000;";
            await pragmas.ExecuteNonQueryAsync(ct);
        }

        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct);
        var version = await ReadVersionAsync(connection, transaction, ct);
        while (version < CurrentSchemaVersion)
        {
            switch (version + 1)
            {
                case 1:
                    await CreateInitialSchemaAsync(connection, transaction, ct);
                    break;
                default:
                    throw new InvalidOperationException($"缺少 Quartz SQLite schema v{version + 1} 迁移");
            }
            version++;
            await using var update = connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText = "UPDATE cs_quartz_schema SET version=$version";
            update.Parameters.AddWithValue("$version", version);
            await update.ExecuteNonQueryAsync(ct);
        }

        if (version != CurrentSchemaVersion)
            throw new InvalidOperationException($"Quartz SQLite schema 版本 {version} 超出应用支持的版本 {CurrentSchemaVersion}");
        await VerifySchemaAsync(connection, transaction, ct);
        await using (var recover = connection.CreateCommand())
        {
            recover.Transaction = transaction;
            recover.CommandText = "UPDATE cs_quartz_run_history SET state='INTERRUPTED', finished_at_utc=$now, error_type='ProcessInterrupted' WHERE state='RUNNING'";
            recover.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
            var count = await recover.ExecuteNonQueryAsync(ct);
            if (count > 0) logger.LogWarning("Quartz 启动时将 {Count} 条遗留执行标记为 INTERRUPTED", count);
        }
        await using (var cleanup = connection.CreateCommand())
        {
            cleanup.Transaction = transaction;
            cleanup.CommandText = "DELETE FROM cs_quartz_run_history WHERE state<>'RUNNING' AND started_at_utc<$cutoff";
            cleanup.Parameters.AddWithValue("$cutoff", DateTimeOffset.UtcNow.AddDays(-options.Value.HistoryRetentionDays).ToString("O"));
            await cleanup.ExecuteNonQueryAsync(ct);
        }
        await transaction.CommitAsync(ct);
    }

    /// <summary>
    /// 生成 Quartz 与管理历史共享的 SQLite 连接串。
    /// </summary>
    public string ConnectionString() => new SqliteConnectionStringBuilder
    {
        DataSource = lease.DatabasePath,
        Mode = SqliteOpenMode.ReadWriteCreate,
        Cache = SqliteCacheMode.Shared,
        DefaultTimeout = 5
    }.ToString();

    /// <summary>
    /// 读取当前版本号；没有版本表时将空数据库视为版本零。
    /// </summary>
    private static async Task<int> ReadVersionAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name='cs_quartz_schema'";
        if (await command.ExecuteScalarAsync(ct) is null) return 0;
        command.CommandText = "SELECT version FROM cs_quartz_schema LIMIT 1";
        var value = await command.ExecuteScalarAsync(ct);
        return value is null or DBNull ? 0 : Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 运行受版本管理的首次官方 Quartz 表结构和应用历史表迁移。
    /// </summary>
    private static async Task CreateInitialSchemaAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct)
    {
        await using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(QuartzSchemaResource)
            ?? throw new InvalidOperationException("Quartz 官方 SQLite schema 资源缺失");
        using var reader = new StreamReader(stream);
        var sql = await reader.ReadToEndAsync(ct);
        await using (var schema = connection.CreateCommand())
        {
            schema.Transaction = transaction;
            schema.CommandText = sql;
            await schema.ExecuteNonQueryAsync(ct);
        }
        await using var metadata = connection.CreateCommand();
        metadata.Transaction = transaction;
        metadata.CommandText = """
            CREATE TABLE cs_quartz_schema (version INTEGER NOT NULL);
            INSERT INTO cs_quartz_schema(version) VALUES (1);
            CREATE TABLE cs_quartz_run_history (
                run_id TEXT PRIMARY KEY,
                fire_instance_id TEXT NOT NULL UNIQUE,
                job_group TEXT NOT NULL,
                job_name TEXT NOT NULL,
                trigger_group TEXT NOT NULL,
                trigger_name TEXT NOT NULL,
                started_at_utc TEXT NOT NULL,
                finished_at_utc TEXT NULL,
                duration_ms INTEGER NULL,
                state TEXT NOT NULL,
                error_type TEXT NULL
            );
            CREATE INDEX ix_cs_quartz_run_history_started ON cs_quartz_run_history(started_at_utc DESC);
            CREATE INDEX ix_cs_quartz_run_history_job ON cs_quartz_run_history(job_group, job_name, started_at_utc DESC);
            CREATE TABLE cs_quartz_disabled_builtin_jobs (
                job_group TEXT NOT NULL,
                job_name TEXT NOT NULL,
                disabled_at_utc TEXT NOT NULL,
                PRIMARY KEY(job_group, job_name)
            );
            """;
        await metadata.ExecuteNonQueryAsync(ct);
    }

    /// <summary>
    /// 验证 Quartz 核心表与本地历史表未被意外删除或改名。
    /// </summary>
    private static async Task VerifySchemaAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name IN ('QRTZ_JOB_DETAILS','QRTZ_TRIGGERS','QRTZ_FIRED_TRIGGERS','QRTZ_CALENDARS','cs_quartz_run_history','cs_quartz_disabled_builtin_jobs')";
        if (Convert.ToInt32(await command.ExecuteScalarAsync(ct), System.Globalization.CultureInfo.InvariantCulture) != 6)
            throw new InvalidOperationException("Quartz SQLite JobStore schema 不完整，请先完成数据库迁移");
    }
}
