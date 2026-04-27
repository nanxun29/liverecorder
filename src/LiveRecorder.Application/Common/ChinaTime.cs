namespace LiveRecorder.Application.Common;

public static class ChinaTime
{
    private static readonly Lazy<TimeZoneInfo> TimeZoneInfoLazy = new(ResolveTimeZoneInfo);

    public static TimeZoneInfo Zone => TimeZoneInfoLazy.Value;

    public static DateTimeOffset ToBeijingTime(DateTimeOffset value)
    {
        var local = TimeZoneInfo.ConvertTime(value, Zone);
        return new DateTimeOffset(local.DateTime, Zone.GetUtcOffset(local.DateTime));
    }

    private static TimeZoneInfo ResolveTimeZoneInfo()
    {
        foreach (var id in new[] { "Asia/Shanghai", "China Standard Time" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }

        return TimeZoneInfo.CreateCustomTimeZone(
            "UTC+08",
            TimeSpan.FromHours(8),
            "UTC+08",
            "UTC+08");
    }
}
