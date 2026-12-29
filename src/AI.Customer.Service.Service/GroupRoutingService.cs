using AI.Customer.Service.Common;
using AI.Customer.Service.Domain.Models;
using AI.Customer.Service.Domain.Ports;

namespace AI.Customer.Service.Service;

/// <summary>
/// 依照各客服组关键词和模型识别说明，为指定助手选择有效接待组。
/// </summary>
/// <param name="model">
/// 动态客服组语义分类端口。
/// </param>
public sealed class GroupRoutingService(IChatModel model)
{
    /// <summary>
    /// 先应用唯一明确关键词命中，再调用一次模型处理多重、模糊或未命中输入，失败时返回助手默认组。
    /// </summary>
    public async Task<GroupRoutingResult> ResolveAsync(RoutingConfiguration configuration, Scope scope, string context, CancellationToken ct)
    {
        var route = configuration.Routes.SingleOrDefault(item => item.AssistantConfigId == scope.AssistantConfigId)
            ?? throw BusinessException.Conflict("助手尚未配置客服分组和默认接待组");
        var groups = route.GroupIds.Select(id => configuration.Groups.SingleOrDefault(group => group.Id == id && group.Enabled && group.Members.Count > 0))
            .Where(group => group is not null).Cast<ReceptionGroup>().ToList();
        var fallback = groups.SingleOrDefault(group => group.Id == route.DefaultGroupId)
            ?? throw BusinessException.Conflict("助手默认接待组已停用或没有有效客服成员");
        var normalized = context.Trim();
        if (normalized.Length == 0)
        {
            return new(fallback, new(null, 0, "CONTEXT_MISSING"), true);
        }

        groups = groups.Where(group => !IsExcluded(group, normalized)).ToList();
        if (groups.Count == 0) throw BusinessException.Conflict("所有可接待组均被排除词排除，请调整分组规则");
        var matching = groups.Where(group => Matches(group, normalized)).ToList();
        if (matching.Count == 1)
        {
            var group = matching[0];
            return new(group, new(group.Id, 1, "KEYWORD"), false) { Context = normalized };
        }

        var candidates = matching.Count > 1 ? matching : groups;
        var classification = await model.ClassifyAsync(scope, normalized,
            candidates, ct);
        if (classification.GroupId is { } groupId && double.IsFinite(classification.Confidence) &&
            classification.Confidence is >= .75 and <= 1)
        {
            var selected = candidates.SingleOrDefault(group => group.Id == groupId);
            if (selected is not null)
            {
                return new(selected, classification, false) { Context = normalized };
            }
        }

        var failure = classification.Source == "MODEL" ? "LOW_CONFIDENCE_OR_INVALID_GROUP" : classification.Source;
        if (IsExcluded(fallback, normalized))
            throw BusinessException.Conflict("未识别出有效接待组，且默认组被排除词排除");
        return new(fallback, new(null, 0, failure), true) { Context = normalized };
    }

    /// <summary>
    /// 检查咨询上下文是否命中该组排除词，供模型候选及事务内最终分配共同校验。
    /// </summary>
    public static bool IsExcluded(ReceptionGroup group, string context) =>
        group.ExcludedKeywords.Any(keyword => context.Contains(keyword, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// 按组配置执行 ANY 或 ALL 匹配，排除词命中优先取消该组候选。
    /// </summary>
    private static bool Matches(ReceptionGroup group, string context)
    {
        if (group.MatchKeywords.Count == 0)
        {
            return false;
        }
        var hits = group.MatchKeywords.Count(keyword => context.Contains(keyword, StringComparison.OrdinalIgnoreCase));
        return group.MatchMode == "ALL" ? hits == group.MatchKeywords.Count : hits > 0;
    }
}

/// <summary>
/// 动态客服组路由结果，明确标记是否使用了助手兜底组。
/// </summary>
/// <param name="Group">
/// 最终有效接待组。
/// </param>
/// <param name="Classification">
/// 关键词或模型识别结果。
/// </param>
/// <param name="UsedDefault">
/// 分类无法确认时是否使用默认接待组。
/// </param>
public sealed record GroupRoutingResult(ReceptionGroup Group, Classification Classification, bool UsedDefault)
{
    /// <summary>
    /// 本次识别的咨询上下文；配置并发变化时仍须按新排除词复核，内容不写入接待记录。
    /// </summary>
    public string Context { get; init; } = "";
}
