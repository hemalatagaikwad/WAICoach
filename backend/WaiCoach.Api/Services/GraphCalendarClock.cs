using System.Globalization;

namespace WaiCoach.Api.Services;

/// <summary>
/// Graph dateTimeTimeZone values. Time is UTC and must not end with Z, because a Z
/// makes Exchange apply the mailbox offset again when timeZone is also UTC.
/// </summary>
public static class GraphCalendarClock
{
    public static DateTime AsUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };

    public static string FormatUtc(DateTime value)
        => AsUtc(value).ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);

    public static bool SameMinute(DateTime left, DateTime right)
    {
        var a = AsUtc(left);
        var b = AsUtc(right);
        return a.Year == b.Year
            && a.Month == b.Month
            && a.Day == b.Day
            && a.Hour == b.Hour
            && a.Minute == b.Minute;
    }
}
