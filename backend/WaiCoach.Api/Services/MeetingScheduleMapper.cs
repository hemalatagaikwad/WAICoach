using WaiCoach.Api.DTOs;
using WaiCoach.Api.Entities;
using WaiCoach.Api.Options;

namespace WaiCoach.Api.Services;

public static class MeetingScheduleMapper
{
    /// <summary>
    /// Scheduled start plus the scenario duration, or the calendar default when the scenario has none.
    /// Same rule as the Teams calendar event end.
    /// </summary>
    public static DateTime ScheduledEndUtc(MeetingSchedule schedule, int defaultDurationMinutes)
    {
        var minutes = schedule.Scenario?.DurationMinutes is > 0
            ? schedule.Scenario.DurationMinutes.Value
            : defaultDurationMinutes;
        return DateTime.SpecifyKind(schedule.ScheduledAt, DateTimeKind.Utc).AddMinutes(minutes);
    }

    public static MeetingScheduleDto ToDto(MeetingSchedule schedule, AppOptions appOptions)
    {
        var sessionCompleted = schedule.PracticeSession is not null
            && string.Equals(schedule.PracticeSession.Status, "Completed", StringComparison.OrdinalIgnoreCase);
        var hasFeedback = schedule.PracticeSession?.Feedback is not null;

        return new MeetingScheduleDto
        {
            Id = schedule.Id,
            Title = schedule.Title,
            ScheduledAt = DateTime.SpecifyKind(schedule.ScheduledAt, DateTimeKind.Utc),
            ScenarioId = schedule.ScenarioId,
            ScenarioName = schedule.Scenario?.Name ?? string.Empty,
            PracticeType = string.IsNullOrWhiteSpace(schedule.Scenario?.PracticeType)
                ? ScenarioPracticeTypes.RolePlay
                : schedule.Scenario!.PracticeType,
            UserId = schedule.UserId,
            UserName = schedule.User?.Name ?? string.Empty,
            AttendeeEmail = schedule.AttendeeEmail,
            Agenda = schedule.Agenda,
            Status = sessionCompleted ? "Completed" : schedule.Status,
            SessionId = schedule.SessionId,
            HasFeedback = hasFeedback,
            CalendarEventId = schedule.CalendarEventId,
            JoinUrl = schedule.JoinUrl,
            AppJoinUrl = appOptions.BuildMeetingJoinUrl(schedule.Id),
            OnlineMeetingId = schedule.OnlineMeetingId,
            AcsCallConnectionId = schedule.AcsCallConnectionId,
            HasTeamsMeeting = TeamsMeetingUrls.IsNativeTeamsJoinUrl(schedule.JoinUrl),
            CreatedAt = DateTime.SpecifyKind(schedule.CreatedAt, DateTimeKind.Utc),
            UpdatedAt = schedule.UpdatedAt.HasValue
                ? DateTime.SpecifyKind(schedule.UpdatedAt.Value, DateTimeKind.Utc)
                : null,
        };
    }
}
