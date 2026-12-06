using AI.Customer.Service.Domain.Ports;
using AI.Customer.Service.Service;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Quartz;

namespace AI.Customer.Service.Service.Workers;

/// <summary>
/// Quartz 执行任务的薄适配器，只负责创建作用域并调用现有业务处理器。
/// </summary>
/// <param name="scopes">
/// 创建每次 Job 执行的独立依赖作用域。
/// </param>
/// <param name="logger">
/// 记录失败类型且不记录异常正文。
/// </param>
public abstract class ScopedQuartzJob(IServiceScopeFactory scopes, ILogger logger)
{
    /// <summary>
    /// 在独立依赖作用域中执行一个业务扫描轮次。
    /// </summary>
    /// <param name="ct">
    /// Quartz 本次执行取消令牌。
    /// </param>
    /// <param name="action">
    /// 使用新作用域运行的业务处理器。
    /// </param>
    /// <param name="failureMessage">
    /// 供运维查看的固定失败描述。
    /// </param>
    protected async ValueTask RunAsync(CancellationToken ct, Func<IServiceProvider, Task> action, string failureMessage)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await action(scope.ServiceProvider);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            logger.LogError("{FailureMessage} Failure={Failure}", failureMessage, error.GetType().Name);
            throw new JobExecutionException(error);
        }
    }
}

/// <summary>
/// 每次 Quartz 触发时运行一次已有可靠任务租约处理器。
/// </summary>
/// <param name="scopes">
/// 创建每次执行的依赖作用域。
/// </param>
/// <param name="logger">
/// 记录扫描失败类型。
/// </param>
[DisallowConcurrentExecution]
public sealed class ReliableTaskDispatchJob(IServiceScopeFactory scopes, ILogger<ReliableTaskDispatchJob> logger)
    : ScopedQuartzJob(scopes, logger), IJob
{
    /// <summary>
    /// 调用可靠任务处理器领取并推进一次有界任务批次。
    /// </summary>
    public ValueTask Execute(IJobExecutionContext context, CancellationToken ct) => RunAsync(ct,
        services => services.GetRequiredService<ReliableTaskProcessor>().RunOnceAsync(ct), "可靠任务扫描失败");
}

/// <summary>
/// 每次 Quartz 触发时评估最多一百个待完成调查候选。
/// </summary>
/// <param name="scopes">
/// 创建每次执行的依赖作用域。
/// </param>
/// <param name="logger">
/// 记录扫描失败类型。
/// </param>
[DisallowConcurrentExecution]
public sealed class SurveyRecoveryJob(IServiceScopeFactory scopes, ILogger<SurveyRecoveryJob> logger)
    : ScopedQuartzJob(scopes, logger), IJob
{
    /// <summary>
    /// 按有界批次读取候选并交由调查服务保留原资格和事务规则。
    /// </summary>
    public ValueTask Execute(IJobExecutionContext context, CancellationToken ct) => RunAsync(ct, async services =>
    {
        var repository = services.GetRequiredService<IConversationRepository>();
        var survey = services.GetRequiredService<SurveyService>();
        var candidates = await repository.SurveyCandidatesAsync(100, ct);
        foreach (var conversation in candidates)
            await survey.EvaluateAsync(conversation.Scope, ct);
    }, "调查恢复扫描失败");
}

/// <summary>
/// 每次 Quartz 触发时检查最多一百个到期接待候选。
/// </summary>
/// <param name="scopes">
/// 创建每次执行的依赖作用域。
/// </param>
/// <param name="logger">
/// 记录候选失败类型。
/// </param>
[DisallowConcurrentExecution]
public sealed class AutoCloseJob(IServiceScopeFactory scopes, ILogger<AutoCloseJob> logger)
    : ScopedQuartzJob(scopes, logger), IJob
{
    /// <summary>
    /// 读取有界到期候选并交由接待服务复核截止时间和接待状态。
    /// </summary>
    public ValueTask Execute(IJobExecutionContext context, CancellationToken ct) => RunAsync(ct, async services =>
    {
        var clock = services.GetRequiredService<TimeProvider>();
        var repository = services.GetRequiredService<IReceptionRepository>();
        var reception = services.GetRequiredService<ReceptionService>();
        var now = clock.GetLocalNow().LocalDateTime;
        var candidates = await repository.AutoCloseCandidatesAsync(now, 100, ct);
        foreach (var candidate in candidates)
        {
            try
            {
                await reception.AutoCloseAsync(candidate.Scope, candidate.Id, clock.GetLocalNow().LocalDateTime, ct);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogWarning("自动结束接待失败 Failure={Failure}", error.GetType().Name);
            }
        }
    }, "自动结束接待扫描失败");
}
