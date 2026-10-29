namespace WaiCoach.Api.DTOs;

public sealed record CalendarTimeUpdateResult(bool Succeeded, bool Skipped, string? ErrorMessage)
{
    public static CalendarTimeUpdateResult Updated() => new(true, false, null);

    public static CalendarTimeUpdateResult NotLinked() => new(true, true, null);

    public static CalendarTimeUpdateResult Failed(string message) => new(false, false, message);
}
