using WaiCoach.Api.DTOs;

namespace WaiCoach.Api.Services;

public interface IGraphCalendarService
{
    Task<CalendarEventResult> CreateCalendarEventAsync(
        string userEmail,
        string title,
        string description,
        DateTime scheduledAt,
        string? attendeeEmail = null,
        string? appJoinUrl = null,
        CancellationToken cancellationToken = default);
}
