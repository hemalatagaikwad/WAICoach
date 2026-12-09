namespace WaiCoach.Api.DTOs;

public class MeetingScheduleDto
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public DateTime ScheduledAt { get; set; }
    /// <summary>ScheduledAt plus the scenario duration (or the calendar default). The live worker asks to continue after this time.</summary>
    public DateTime ScheduledEndAt { get; set; }
    public Guid ScenarioId { get; set; }
    public string ScenarioName { get; set; } = string.Empty;
    /// <summary>RolePlay or Interview. The live worker uses this only to wait longer during interviews.</summary>
    public string PracticeType { get; set; } = "RolePlay";
    public Guid UserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string? AttendeeEmail { get; set; }
    public string? Agenda { get; set; }
    public string Status { get; set; } = string.Empty;
    public Guid? SessionId { get; set; }
    public bool HasFeedback { get; set; }
    public string? CalendarEventId { get; set; }
    public string? JoinUrl { get; set; }
    public string? AppJoinUrl { get; set; }
    public string? OnlineMeetingId { get; set; }
    public string? AcsCallConnectionId { get; set; }
    /// <summary>True when the coach placed a 1:1 Teams call that can hear the learner and reply.</summary>
    public bool TwoWayPeerCall { get; set; }
    /// <summary>Derived live-join state: NotJoined, SessionStarted, InMeeting, LiveAudio, OneToOneCall, or Ended.</summary>
    public string JoinState { get; set; } = "NotJoined";
    public bool HasTeamsMeeting { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
