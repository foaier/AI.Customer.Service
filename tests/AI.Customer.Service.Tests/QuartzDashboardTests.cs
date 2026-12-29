using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Quartz;

namespace AI.Customer.Service.Tests;

/// <summary>
/// 验证 Quartz SQLite 调度、Dashboard 权限及管理 API 的生命周期。
/// </summary>
[TestClass]
public sealed class QuartzDashboardTests
{
    /// <summary>
    /// 验证鉴权、计划校验、Calendar 操作及重启后的 SQLite 状态恢复。
    /// </summary>
    [TestMethod]
    public async Task DashboardEnforcesAccessAndPersistsManagedSchedulesAcrossRestart()
    {
        var directory = Path.Combine(Path.GetTempPath(), "ai-customer-service-tests", Guid.NewGuid().ToString("N"));
        var manualJobName = "manual-" + Guid.NewGuid().ToString("N");
        var triggerGroup = "group-" + Guid.NewGuid().ToString("N");
        var first = new TestApplication(directory, removeDirectoryOnDispose: false) { QuartzOwnerEnabled = true };
        try
        {
            var expectedQuartzPath = Path.GetFullPath(Path.Combine(directory, "quartz.db"));
            Assert.AreEqual(expectedQuartzPath, first.Services.GetRequiredService<AI.Customer.Service.Web.Quartz.QuartzOwnerLease>().DatabasePath);

            using var anonymous = first.CreateClient();
            using var regular = first.Client("ordinary-user");
            using var admin = first.Client("quartz-admin");

            Assert.AreEqual(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/quartz/scheduler")).StatusCode);
            Assert.AreEqual(HttpStatusCode.Forbidden, (await regular.GetAsync("/api/quartz/scheduler")).StatusCode);
            Assert.AreEqual(HttpStatusCode.OK, (await anonymous.GetAsync("/quartz")).StatusCode);
            using (var response = await admin.GetAsync("/api/quartz/jobs/invalid!/name"))
                Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
            using (var response = await admin.PostAsJsonAsync("/api/quartz/triggers/invalid!/name/pause", new { }))
                Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);

            using (var response = await admin.GetAsync("/api/quartz/scheduler"))
            {
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                Assert.IsTrue(json.RootElement.GetProperty("persistent").GetBoolean());
            }

            var scheduler = await first.Services.GetRequiredService<ISchedulerFactory>().GetScheduler();
            var diagnosticJobs = await scheduler.QueryJobs(new JobQuery { Skip = 0, Take = 200 });
            foreach (var header in diagnosticJobs.Items)
            {
                var detail = await scheduler.GetJobDetail(header.Key);
                Assert.IsTrue(detail!.ConcurrentExecutionDisallowed, header.Key.ToString());
                Assert.IsNotNull(detail.JobType.Type, header.Key.ToString());
            }

            using (var response = await admin.GetAsync("/api/quartz/jobs"))
            {
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                var names = json.RootElement.EnumerateArray().Select(value => value.GetProperty("group").GetString() + "/" + value.GetProperty("name").GetString()).ToArray();
                CollectionAssert.IsSubsetOf(new[] { "system/reliable-task-dispatch", "system/survey-recovery", "system/auto-close" }, names);
            }

            await scheduler.TriggerJob(new JobKey("survey-recovery", "system"));
            JsonElement? historyEntry = null;
            for (var attempt = 0; attempt < 40 && historyEntry is null; attempt++)
            {
                using var response = await admin.GetAsync("/api/quartz/history?search=survey-recovery&page=1&pageSize=10");
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                var candidate = json.RootElement.GetProperty("items").EnumerateArray()
                    .FirstOrDefault(item => item.GetProperty("jobName").GetString() == "survey-recovery");
                if (candidate.ValueKind != JsonValueKind.Undefined) historyEntry = candidate.Clone();
                if (historyEntry is null) await Task.Delay(50);
            }
            Assert.IsNotNull(historyEntry, "手动触发的扫描任务应写入执行历史");
            Assert.IsTrue(historyEntry.Value.TryGetProperty("state", out _));
            Assert.IsFalse(historyEntry.Value.TryGetProperty("exceptionMessage", out _));

            var failingJobKey = new JobKey("history-redaction-probe", "tests");
            await scheduler.AddJob(JobBuilder.Create<QuartzHistoryFailureJob>().WithIdentity(failingJobKey).StoreDurably().Build(), new AddJobOptions());
            await scheduler.TriggerJob(failingJobKey);
            string? failedHistoryJson = null;
            for (var attempt = 0; attempt < 40 && failedHistoryJson is null; attempt++)
            {
                using var response = await admin.GetAsync("/api/quartz/history?search=history-redaction-probe&page=1&pageSize=10");
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
                var body = await response.Content.ReadAsStringAsync();
                using var json = JsonDocument.Parse(body);
                var failedRecord = json.RootElement.GetProperty("items").EnumerateArray()
                    .FirstOrDefault(item => item.GetProperty("jobName").GetString() == failingJobKey.Name && item.GetProperty("state").GetString() == "FAILED");
                if (failedRecord.ValueKind != JsonValueKind.Undefined)
                {
                    failedHistoryJson = body;
                }
                else await Task.Delay(50);
            }
            Assert.IsNotNull(failedHistoryJson, "失败任务应写入 Quartz 执行历史");
            StringAssert.Contains(failedHistoryJson, "InvalidOperationException");
            Assert.IsFalse(failedHistoryJson.Contains("sensitive exception payload", StringComparison.Ordinal));
            Assert.IsFalse(failedHistoryJson.Contains("exceptionMessage", StringComparison.Ordinal));

            var succeedingJobKey = new JobKey("after-failure-probe", "tests");
            await scheduler.AddJob(JobBuilder.Create<QuartzHistorySuccessJob>().WithIdentity(succeedingJobKey).StoreDurably().Build(), new AddJobOptions());
            await scheduler.TriggerJob(succeedingJobKey);
            string? succeededHistoryJson = null;
            for (var attempt = 0; attempt < 40 && succeededHistoryJson is null; attempt++)
            {
                using var response = await admin.GetAsync("/api/quartz/history?search=after-failure-probe&page=1&pageSize=10");
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
                var body = await response.Content.ReadAsStringAsync();
                using var json = JsonDocument.Parse(body);
                if (json.RootElement.GetProperty("items").EnumerateArray().Any(item =>
                    item.GetProperty("jobName").GetString() == succeedingJobKey.Name && item.GetProperty("state").GetString() == "SUCCEEDED"))
                    succeededHistoryJson = body;
                else await Task.Delay(50);
            }
            Assert.IsNotNull(succeededHistoryJson, "Quartz 在失败任务后仍应继续执行并记录后续 Job");

            using (var response = await SendAsync(admin, HttpMethod.Post, "/api/quartz/jobs", new
            {
                typeId = "System.Diagnostics.Process, System.Diagnostics.Process",
                name = "untrusted-type",
                group = "manual"
            }))
            {
                Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
            }

            using (var response = await SendAsync(admin, HttpMethod.Post, "/api/quartz/jobs", new
            {
                typeId = "reliable-task-dispatch",
                name = manualJobName,
                group = "manual"
            }))
            {
                Assert.AreEqual(HttpStatusCode.Created, response.StatusCode, await response.Content.ReadAsStringAsync());
            }
            using (var response = await SendAsync(admin, HttpMethod.Post, "/api/quartz/jobs", new
            {
                typeId = "reliable-task-dispatch",
                name = manualJobName,
                group = "manual"
            }))
                Assert.AreEqual(HttpStatusCode.Conflict, response.StatusCode);

            var jobPath = $"/api/quartz/jobs/manual/{Uri.EscapeDataString(manualJobName)}";
            using (var response = await admin.GetAsync(jobPath))
            {
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                Assert.AreEqual("UNSCHEDULED", json.RootElement.GetProperty("job").GetProperty("status").GetString());
                Assert.AreEqual(0, json.RootElement.GetProperty("triggers").GetArrayLength());
            }
            var triggerPath = $"/api/quartz/triggers/{triggerGroup}/manual";
            object SimpleRequest(int intervalSeconds) => new
            {
                jobGroup = "manual",
                jobName = manualJobName,
                scheduleType = "simple",
                cronExpression = (string?)null,
                timeZoneId = (string?)null,
                repeatIntervalSeconds = intervalSeconds,
                repeatCount = 3,
                misfirePolicy = "NextWithRemainingCount",
                startAt = DateTimeOffset.UtcNow.AddDays(2),
                endAt = (DateTimeOffset?)null,
                calendarName = (string?)null
            };
            var trigger = new
            {
                jobGroup = "manual",
                jobName = manualJobName,
                scheduleType = "simple",
                cronExpression = (string?)null,
                timeZoneId = (string?)null,
                repeatIntervalSeconds = 60,
                repeatCount = 3,
                misfirePolicy = "NextWithRemainingCount",
                startAt = DateTimeOffset.UtcNow.AddDays(2),
                endAt = (DateTimeOffset?)null,
                calendarName = (string?)null
            };
            foreach (var interval in new[] { 0, 31_536_001 })
                using (var response = await SendAsync(admin, HttpMethod.Put, triggerPath, SimpleRequest(interval)))
                    Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
            using (var response = await SendAsync(admin, HttpMethod.Put, triggerPath, new
            {
                jobGroup = "manual",
                jobName = manualJobName,
                scheduleType = "cron",
                cronExpression = "invalid cron",
                timeZoneId = "UTC",
                repeatIntervalSeconds = (int?)null,
                repeatCount = (int?)null,
                misfirePolicy = "DoNothing",
                startAt = DateTimeOffset.UtcNow.AddDays(2),
                endAt = (DateTimeOffset?)null,
                calendarName = (string?)null
            }))
                Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
            using (var response = await SendAsync(admin, HttpMethod.Put, triggerPath, new
            {
                jobGroup = "manual",
                jobName = manualJobName,
                scheduleType = "cron",
                cronExpression = "0 0/5 * * * ?",
                timeZoneId = "Mars/Olympus",
                repeatIntervalSeconds = (int?)null,
                repeatCount = (int?)null,
                misfirePolicy = "DoNothing",
                startAt = DateTimeOffset.UtcNow.AddDays(2),
                endAt = (DateTimeOffset?)null,
                calendarName = (string?)null
            }))
                Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
            using (var response = await SendAsync(admin, HttpMethod.Put, triggerPath, trigger))
            {
                Assert.AreEqual(HttpStatusCode.Created, response.StatusCode, await response.Content.ReadAsStringAsync());
            }

            using (var response = await admin.GetAsync("/api/quartz/triggers"))
            {
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                var summary = json.RootElement.EnumerateArray().Single(value => value.GetProperty("name").GetString() == "manual");
                Assert.AreEqual(60, summary.GetProperty("repeatIntervalSeconds").GetInt32());
                Assert.AreEqual(3, summary.GetProperty("repeatCount").GetInt32());
                Assert.AreEqual("NextWithRemainingCount", summary.GetProperty("misfirePolicy").GetString());
            }

            using (var response = await admin.GetAsync("/api/quartz/jobs?status=ACTIVE"))
            {
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
                var body = await response.Content.ReadAsStringAsync();
                using var json = JsonDocument.Parse(body);
                Assert.IsTrue(json.RootElement.EnumerateArray().Any(value => value.GetProperty("name").GetString() == manualJobName), body);
            }
            using (var response = await admin.GetAsync("/api/quartz/jobs?status=NOT_A_STATE"))
                Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
            using (var response = await admin.GetAsync("/api/quartz/triggers?status=NOT_A_STATE"))
                Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
            using (var response = await admin.GetAsync("/api/quartz/triggers?status=Normal"))
            {
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                Assert.IsTrue(json.RootElement.EnumerateArray().Any(value => value.GetProperty("name").GetString() == "manual"));
            }

            using (var response = await admin.PostAsync(jobPath + "/pause", null))
                Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);
            using (var response = await admin.GetAsync("/api/quartz/jobs?status=PAUSED"))
            {
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                Assert.IsTrue(json.RootElement.EnumerateArray().Any(value => value.GetProperty("name").GetString() == manualJobName));
            }
            using (var response = await admin.PostAsync(jobPath + "/resume", null))
                Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);

            var replacementTrigger = new
            {
                jobGroup = "manual",
                jobName = manualJobName,
                scheduleType = "simple",
                cronExpression = (string?)null,
                timeZoneId = (string?)null,
                repeatIntervalSeconds = 120,
                repeatCount = 4,
                misfirePolicy = "NextWithRemainingCount",
                startAt = DateTimeOffset.UtcNow.AddDays(2),
                endAt = (DateTimeOffset?)null,
                calendarName = (string?)null
            };
            using (var response = await SendAsync(admin, HttpMethod.Put, triggerPath, replacementTrigger))
            {
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                Assert.AreEqual(120, json.RootElement.GetProperty("repeatIntervalSeconds").GetInt32());
            }

            using (var response = await admin.PostAsync($"/api/quartz/triggers/{triggerGroup}/manual/pause", null))
                Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);
            using (var response = await admin.GetAsync("/api/quartz/triggers?status=Paused"))
            {
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                Assert.IsTrue(json.RootElement.EnumerateArray().Any(value => value.GetProperty("name").GetString() == "manual"));
            }
            using (var response = await admin.PostAsync($"/api/quartz/triggers/{triggerGroup}/manual/resume", null))
                Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);
            using (var response = await admin.PostAsync("/api/quartz/jobs/system/survey-recovery/trigger", null))
                Assert.AreEqual(HttpStatusCode.Accepted, response.StatusCode);

            using (var response = await SendAsync(admin, HttpMethod.Post, "/api/quartz/calendars/holidays", new
            {
                timeZoneId = "Asia/Shanghai",
                excludedDates = new[] { "2027-01-01" }
            }))
                Assert.AreEqual(HttpStatusCode.Created, response.StatusCode, await response.Content.ReadAsStringAsync());
            using (var response = await SendAsync(admin, HttpMethod.Put, "/api/quartz/calendars/holidays", new
            {
                timeZoneId = "UTC",
                excludedDates = new[] { "2027-01-01", "2027-01-02" }
            }))
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            using (var response = await SendAsync(admin, HttpMethod.Delete, "/api/quartz/calendars/holidays", new { confirm = false }))
                Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
            using (var response = await SendAsync(admin, HttpMethod.Delete, "/api/quartz/calendars/holidays", new { confirm = true }))
                Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);

            using (var response = await admin.PostAsync("/api/quartz/scheduler/pause", null))
                Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);
            using (var response = await admin.GetAsync("/api/quartz/scheduler"))
            {
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                Assert.IsTrue(json.RootElement.GetProperty("isPaused").GetBoolean());
            }
            using (var response = await admin.PostAsync("/api/quartz/scheduler/resume", null))
                Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);

            using (var response = await SendAsync(admin, HttpMethod.Delete, "/api/quartz/jobs/system/auto-close", new { confirm = true }))
                Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);
        }
        finally
        {
            await first.DisposeAsync();
        }

        await using var restarted = new TestApplication(directory) { QuartzOwnerEnabled = true };
        using var restartedAdmin = restarted.Client("quartz-admin");
        using (var response = await restartedAdmin.GetAsync("/api/quartz/jobs"))
        {
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.IsTrue(json.RootElement.EnumerateArray().Any(value => value.GetProperty("name").GetString() == manualJobName));
            Assert.IsFalse(json.RootElement.EnumerateArray().Any(value => value.GetProperty("name").GetString() == "auto-close"));
        }
        using (var response = await restartedAdmin.GetAsync("/api/quartz/triggers"))
        {
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var persisted = json.RootElement.EnumerateArray().Single(value =>
                value.GetProperty("group").GetString() == triggerGroup && value.GetProperty("name").GetString() == "manual");
            Assert.AreEqual(120, persisted.GetProperty("repeatIntervalSeconds").GetInt32());
            Assert.AreEqual(4, persisted.GetProperty("repeatCount").GetInt32());
        }
        using (var response = await SendAsync(restartedAdmin, HttpMethod.Delete, $"/api/quartz/triggers/{triggerGroup}/manual", new { confirm = false }))
            Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        using (var response = await SendAsync(restartedAdmin, HttpMethod.Delete, $"/api/quartz/triggers/{triggerGroup}/manual", new { confirm = true }))
            Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);
        using (var response = await SendAsync(restartedAdmin, HttpMethod.Delete, $"/api/quartz/jobs/manual/{Uri.EscapeDataString(manualJobName)}", new { confirm = false }))
            Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        using (var response = await SendAsync(restartedAdmin, HttpMethod.Delete, $"/api/quartz/jobs/manual/{Uri.EscapeDataString(manualJobName)}", new { confirm = true }))
            Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);
        using (var response = await restartedAdmin.GetAsync($"/api/quartz/jobs/manual/{Uri.EscapeDataString(manualJobName)}"))
            Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
        using (var response = await restartedAdmin.PostAsync("/api/quartz/jobs/system/auto-close/restore", null))
            Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);
        using (var response = await restartedAdmin.GetAsync("/api/quartz/jobs"))
        {
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.IsTrue(json.RootElement.EnumerateArray().Any(value => value.GetProperty("name").GetString() == "auto-close"));
        }
    }

    /// <summary>
    /// 验证未启用 Scheduler Owner 的实例不会开启 Quartz 管理操作。
    /// </summary>
    [TestMethod]
    public async Task NonOwnerReturnsUnavailableToAuthenticatedDashboardRequests()
    {
        await using var application = new TestApplication();
        using var admin = application.Client("quartz-admin");
        using var response = await admin.GetAsync("/api/quartz/scheduler");
        Assert.AreEqual(HttpStatusCode.ServiceUnavailable, response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    /// <summary>
    /// 验证错过多个扫描周期的 Simple Trigger 只恢复到下一次计划，不连续补跑旧周期。
    /// </summary>
    [TestMethod]
    public async Task SimpleTriggerMisfireSkipsMissedExecutionsInsteadOfCatchingUp()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddQuartz(quartz =>
        {
            quartz.UseDefaultThreadPool(pool => pool.MaxConcurrency = 2);
            quartz.ConfigureScheduler(settings =>
            {
                settings.InstanceName = "misfire-integration-" + Guid.NewGuid().ToString("N");
                settings.IdleWaitTime = TimeSpan.FromSeconds(1);
            });
            quartz.UseInMemoryStore(options => options.MisfireThreshold = TimeSpan.FromMilliseconds(100));
        });
        await using var provider = services.BuildServiceProvider();
        var scheduler = await provider.GetRequiredService<ISchedulerFactory>().GetScheduler();
        var jobKey = new JobKey("misfire-probe-" + Guid.NewGuid().ToString("N"), "tests");
        var triggerKey = new TriggerKey("misfire-probe-" + Guid.NewGuid().ToString("N"), "tests");
        QuartzMisfireProbeJob.Reset();

        try
        {
            var job = JobBuilder.Create<QuartzMisfireProbeJob>().WithIdentity(jobKey).StoreDurably().Build();
            var trigger = TriggerBuilder.Create().WithIdentity(triggerKey).ForJob(jobKey).StartAt(DateTimeOffset.UtcNow.AddMinutes(-10))
                .WithSimpleSchedule(schedule => schedule.WithInterval(TimeSpan.FromSeconds(10)).RepeatForever()
                    .WithMisfireInstruction(SimpleTriggerMisfireInstruction.NextWithRemainingCount)).Build();
            await scheduler.AddJob(job, new AddJobOptions());
            await scheduler.ScheduleTrigger(trigger, TriggerConflict.Throw);
            await scheduler.Start();

            var deadline = DateTimeOffset.UtcNow.AddSeconds(2);
            while (DateTimeOffset.UtcNow < deadline && QuartzMisfireProbeJob.ExecutionCount == 0)
                await Task.Delay(25);
            await Task.Delay(250);

            Assert.IsTrue(QuartzMisfireProbeJob.ExecutionCount <= 1,
                "Quartz should skip missed intervals instead of firing every overdue occurrence.");
            var persistedTrigger = await scheduler.GetTrigger(triggerKey);
            Assert.IsNotNull(persistedTrigger);
            Assert.IsTrue(persistedTrigger.NextFireTimeUtc.HasValue && persistedTrigger.NextFireTimeUtc.Value > DateTimeOffset.UtcNow,
                "The next trigger time should be in the future after applying the misfire policy.");
        }
        finally
        {
            await scheduler.Shutdown();
        }
    }

    /// <summary>
    /// 发送供 Dashboard 集成测试使用的 JSON API 请求。
    /// </summary>
    private static Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, object body)
    {
        var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) };
        return client.SendAsync(request);
    }
}

/// <summary>
/// 在 Quartz 集成测试中生成带敏感正文的失败记录，以验证 Dashboard 只保留异常类型。
/// </summary>
public sealed class QuartzHistoryFailureJob : IJob
{
    /// <summary>
    /// 抛出包含哨兵文本的异常，供执行历史脱敏断言使用。
    /// </summary>
    /// <param name="context">
    /// Quartz 本次任务执行上下文。
    /// </param>
    /// <param name="ct">
    /// Quartz 本次任务的取消令牌。
    /// </param>
    /// <returns>
    /// 表示失败任务的异步执行操作。
    /// </returns>
    public ValueTask Execute(IJobExecutionContext context, CancellationToken ct) =>
        ValueTask.FromException(new InvalidOperationException("sensitive exception payload"));
}

/// <summary>
/// 在失败任务之后完成一次无副作用执行，验证 Scheduler 仍能调度后续任务。
/// </summary>
public sealed class QuartzHistorySuccessJob : IJob
{
    /// <summary>
    /// 按取消令牌完成一次测试用 Quartz 执行。
    /// </summary>
    /// <param name="context">
    /// Quartz 本次任务执行上下文。
    /// </param>
    /// <param name="ct">
    /// Quartz 本次任务的取消令牌。
    /// </param>
    /// <returns>
    /// 表示任务完成的异步操作。
    /// </returns>
    public ValueTask Execute(IJobExecutionContext context, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// 统计 Quartz misfire 集成验证期间发生的执行次数。
/// </summary>
public sealed class QuartzMisfireProbeJob : IJob
{
    private static int executedCount;

    /// <summary>
    /// 获取该测试探针在当前进程中的执行次数。
    /// </summary>
    public static int ExecutionCount => Volatile.Read(ref executedCount);

    /// <summary>
    /// 清零该测试探针的执行计数。
    /// </summary>
    public static void Reset() => Interlocked.Exchange(ref executedCount, 0);

    /// <summary>
    /// 记录一次 misfire 恢复后的任务执行。
    /// </summary>
    /// <param name="context">
    /// Quartz 本次任务执行上下文。
    /// </param>
    /// <param name="ct">
    /// Quartz 本次任务的取消令牌。
    /// </param>
    /// <returns>
    /// 表示任务计数完成的异步操作。
    /// </returns>
    public ValueTask Execute(IJobExecutionContext context, CancellationToken ct)
    {
        Interlocked.Increment(ref executedCount);
        return ValueTask.CompletedTask;
    }
}
