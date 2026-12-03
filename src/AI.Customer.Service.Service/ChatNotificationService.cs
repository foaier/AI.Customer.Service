using System.Text.RegularExpressions;
using AI.Customer.Service.Api.Contracts;
using AI.Customer.Service.Common;
using AI.Customer.Service.Domain.Models;
using AI.Customer.Service.Domain.Ports;

namespace AI.Customer.Service.Service;

/// <summary>
/// 在同一事务内按版本保存消息推送开关和企业微信群配置。
/// </summary>
public sealed class ChatNotificationService(IConfigurationRepository repository, IUnitOfWork transactions, INotificationPort notification)
{
    /// <summary>
    /// 读取不存在的配置仅返回禁用草稿，不初始化持久行。
    /// </summary>
    public async Task<ChatNotificationConfiguration> GetAsync(Actor actor, CancellationToken ct) =>
        await repository.ChatNotificationAsync(ct) ?? new() { Id = "chat", Version = 0 };

    /// <summary>
    /// 保存完整企微群映射，未提交的开关和站点沿用原值；启用时必须具备完整配置。
    /// </summary>
    public Task<ChatNotificationConfiguration> SaveAsync(Actor actor, ChatNotificationCommand command, CancellationToken ct) =>
        transactions.ExecuteAsync(async () =>
        {
            var saved = await repository.ChatNotificationAsync(ct);
            if (command.Version < 0 || (saved?.Version ?? 0) != command.Version) throw BusinessException.Conflict("群通知配置版本已变化，请重新加载");
            if (command.ChatGroup is null || command.ChatGroup.Count > 7) throw BusinessException.Invalid("群配置无效");
            var value = new ChatNotificationConfiguration
            {
                Id = "chat",
                Version = command.Version + 1,
                Enabled = command.Enabled ?? saved?.Enabled ?? false,
                PublicBaseUrl = (command.PublicBaseUrl ?? saved?.PublicBaseUrl ?? "").Trim().TrimEnd('/')
            };
            foreach (var (key, raw) in command.ChatGroup)
            {
                var category = key switch { "EXHIBITOR" => "SALES", "MEDIA" => "FINANCE", "OTHER" => "EMP", _ => key };
                var id = raw?.Trim() ?? "";
                if (category is not ("SALES" or "VISITOR" or "FINANCE" or "EMP")) throw BusinessException.Invalid("通知群类别无效");
                if (id.Length == 0) continue;
                var valid = Regex.IsMatch(id, "\\A[A-Za-z0-9_-]{10,200}\\z");
                if (!valid || (value.ChatGroup.TryGetValue(category, out var prior) && prior != id)) throw BusinessException.Invalid("群 ID 无效或同类别映射冲突");
                value.ChatGroup[category] = id;
            }
            if (value.PublicBaseUrl.Length > 0) ValidatePublicUrl(value.PublicBaseUrl);
            if (value.Enabled)
            {
                ValidatePublicUrl(value.PublicBaseUrl);
                if (value.ChatGroup.Count != 4) throw BusinessException.Invalid("启用通知前请填写四类群 ID");
            }
            if (saved is null) { repository.AddChatNotification(value); return value; }
            saved.Enabled = value.Enabled;
            saved.PublicBaseUrl = value.PublicBaseUrl;
            saved.ChatGroup = value.ChatGroup;
            saved.Version = value.Version;
            return saved;
        }, ct);

    /// <summary>
    /// 链接只接受无账号、查询和片段的 HTTPS 站点根地址。
    /// </summary>
    public static void ValidatePublicUrl(string value)
    {
        if (value.Length > 256 || !Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            string.IsNullOrEmpty(uri.Host) || uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0)
            throw BusinessException.Invalid("请填写有效 HTTPS 客服站点地址，不含账号、查询参数或片段");
    }

    /// <summary>
    /// 返回管理员可编辑的企微配置和只读部署开关状态，便于确认推送是否能够生效。
    /// </summary>
    public object View(ChatNotificationConfiguration value) => new
    {
        value.Version,
        value.Enabled,
        deploymentEnabled = notification.Enabled,
        value.PublicBaseUrl,
        value.ChatGroup
    };
}
