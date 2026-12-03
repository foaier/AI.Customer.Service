using System.Globalization;
using System.Text.Json;
using AI.Customer.Service.Common;
using AI.Customer.Service.Domain.Models;
using AI.Customer.Service.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AI.Customer.Service.Tests;

/// <summary>
/// 验证本地时间在接口、数据库和营业时区之间保持正确含义。
/// </summary>
[TestClass]
public sealed class LocalTimeTests
{
    /// <summary>
    /// 数据库无时区值输出当地偏移，原时分秒不发生二次转换。
    /// </summary>
    [TestMethod]
    public void StoredTimeSerializesWithLocalOffset()
    {
        var stored = new DateTime(2026, 11, 9, 11, 0, 0);
        var json = JsonSerializer.SerializeToElement(stored, JsonDefaults.Options);
        var output = json.GetDateTimeOffset();
        Assert.AreEqual(stored, output.DateTime);
        Assert.AreEqual(TimeZoneInfo.Local.GetUtcOffset(stored), output.Offset);
        StringAssert.Contains(json.GetString()!, "T11:00:00");
    }

    /// <summary>
    /// 有偏移的输入按实际瞬间转换，无偏移的输入直接使用服务器本地时分秒。
    /// </summary>
    [TestMethod]
    public void JsonInputsNormalizeToServerLocalTime()
    {
        foreach (var input in new[] { "2026-11-09T11:00:00+08:00", "2026-11-09T03:00:00Z" })
        {
            var actual = JsonSerializer.Deserialize<DateTime>($"\"{input}\"", JsonDefaults.Options);
            Assert.AreEqual(DateTimeOffset.Parse(input, CultureInfo.InvariantCulture).LocalDateTime, actual);
            Assert.AreEqual(DateTimeKind.Local, actual.Kind);
        }
        var local = JsonSerializer.Deserialize<DateTime>("\"2026-11-09T11:00:00\"", JsonDefaults.Options);
        Assert.AreEqual(new DateTime(2026, 11, 9, 11, 0, 0, DateTimeKind.Local), local);
        Assert.AreEqual(DateTimeKind.Local, local.Kind);
    }

    /// <summary>
    /// 不同营业时区的边界返回服务器本地时间，跨日营业日期保持准确。
    /// </summary>
    [TestMethod]
    public void CalendarReturnsLocalBoundariesForAnotherZone()
    {
        var policy = new CalendarPolicy { Zone = "America/New_York" };
        var instant = new DateTimeOffset(2026, 11, 9, 11, 0, 0, TimeSpan.FromHours(-5));
        var window = policy.Evaluate(instant.LocalDateTime);
        Assert.IsTrue(window.Open);
        Assert.AreEqual(instant.AddHours(-1).LocalDateTime, window.NextOpensAt);
        Assert.AreEqual(instant.AddHours(6).LocalDateTime, window.ClosesAt);
        Assert.AreEqual(DateTimeKind.Local, window.ClosesAt.Kind);
    }

    /// <summary>
    /// 金仓兼容模式中的业务时间全部使用无时区列，允许写入本地 DateTime。
    /// </summary>
    [TestMethod]
    public void KingbaseUsesLocalTimestampColumns()
    {
        var options = new DbContextOptionsBuilder<CustomerServiceDbContext>()
            .UseNpgsql("Host=localhost;Database=schema_only;Username=schema_only").Options;
        using var db = new CustomerServiceDbContext(options);
        var timestamps = db.Model.GetEntityTypes().SelectMany(entity => entity.GetProperties())
            .Where(property => property.ClrType == typeof(DateTime) || property.ClrType == typeof(DateTime?)).ToArray();
        Assert.IsTrue(timestamps.Length > 0);
        Assert.IsTrue(timestamps.All(property => property.GetColumnType() == "timestamp without time zone"));
    }
}
