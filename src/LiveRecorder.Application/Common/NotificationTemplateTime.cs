using System.Globalization;

namespace LiveRecorder.Application.Common;

/// <summary>
/// Builds standardized Beijing-time (UTC+8) date/time tokens for email and webhook notification templates.
/// </summary>
public static class NotificationTemplateTime
{
    private static readonly string[] ChineseWeekdays =
    [
        "星期日",
        "星期一",
        "星期二",
        "星期三",
        "星期四",
        "星期五",
        "星期六"
    ];

    public static Dictionary<string, object?> ToObjectDictionary(DateTimeOffset utcNow)
    {
        var beijing = ChinaTime.ToBeijingTime(utcNow);
        return new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["iso"] = beijing.ToString("O", CultureInfo.InvariantCulture),
            ["dateTime"] = beijing.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            ["date"] = beijing.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["time"] = beijing.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
            ["year"] = beijing.ToString("yyyy", CultureInfo.InvariantCulture),
            ["month"] = beijing.ToString("MM", CultureInfo.InvariantCulture),
            ["day"] = beijing.ToString("dd", CultureInfo.InvariantCulture),
            ["hour"] = beijing.ToString("HH", CultureInfo.InvariantCulture),
            ["minute"] = beijing.ToString("mm", CultureInfo.InvariantCulture),
            ["second"] = beijing.ToString("ss", CultureInfo.InvariantCulture),
            ["weekday"] = ChineseWeekdays[(int)beijing.DayOfWeek],
            ["unixTimestamp"] = beijing.ToUnixTimeSeconds()
        };
    }

    public static void AppendToStringMap(IDictionary<string, string?> target, DateTimeOffset utcNow)
    {
        var beijing = ChinaTime.ToBeijingTime(utcNow);
        target["dateTime"] = beijing.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        target["date"] = beijing.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        target["time"] = beijing.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        target["year"] = beijing.ToString("yyyy", CultureInfo.InvariantCulture);
        target["month"] = beijing.ToString("MM", CultureInfo.InvariantCulture);
        target["day"] = beijing.ToString("dd", CultureInfo.InvariantCulture);
        target["hour"] = beijing.ToString("HH", CultureInfo.InvariantCulture);
        target["minute"] = beijing.ToString("mm", CultureInfo.InvariantCulture);
        target["second"] = beijing.ToString("ss", CultureInfo.InvariantCulture);
        target["weekday"] = ChineseWeekdays[(int)beijing.DayOfWeek];
        target["unixTimestamp"] = beijing.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
    }
}
