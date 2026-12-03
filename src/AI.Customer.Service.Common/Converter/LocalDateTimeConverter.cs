using System.Text.Json;
using System.Text.Json.Serialization;

namespace AI.Customer.Service.Common.Converter;

/// <summary>
/// 接口和持久化 JSON 统一使用服务器本地时间，并携带当地时区偏移。
/// </summary>
public sealed class LocalDateTimeConverter : JsonConverter<DateTime>
{
    /// <summary>
    /// 将带偏移的输入转换为本地时间，无偏移的输入直接视为本地时间。
    /// </summary>
    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.GetDateTimeOffset().LocalDateTime;

    /// <summary>
    /// 数据库无 Kind 时间按本地时间输出，使浏览器和实时消息使用相同的时间含义。
    /// </summary>
    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) =>
        writer.WriteStringValue(LocalTime.Normalize(value));
}
