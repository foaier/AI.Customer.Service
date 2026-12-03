using System.Text.Json;
using System.Text.Json.Serialization;
using AI.Customer.Service.Common.Converter;

namespace AI.Customer.Service.Common;

/// <summary>
/// 业务回执、配置和持久复杂值统一使用的 JSON 契约
/// </summary>
public static class JsonDefaults
{
    /// <summary>
    /// 统一使用 camelCase 字段和枚举名称
    /// </summary>
    public static JsonSerializerOptions Options { get; } = Create();

    /// <summary>
    /// 创建独立且固定的序列化配置
    /// </summary>
    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
        options.Converters.Add(new LocalDateTimeConverter());
        return options;
    }
}
