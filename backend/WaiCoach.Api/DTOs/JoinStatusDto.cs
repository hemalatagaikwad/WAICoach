namespace WaiCoach.Api.DTOs;

/// <summary>
/// Real join-live status for the learner UI. Poll this while joining instead of
/// guessing progress from elapsed time.
/// </summary>
public class JoinStatusDto
{
    public required MeetingScheduleDto Meeting { get; set; }

    /// <summary>
    /// Real stage: not-joined, starting-coach-session, connecting-live-audio,
    /// starting-one-to-one-call, live-audio-attached, in-meeting,
    /// one-to-one-call, or ended.
    /// </summary>
    public string Stage { get; set; } = "not-joined";

    /// <summary>True while POST /join-live is still running on the server.</summary>
    public bool JoinInProgress { get; set; }

    /// <summary>True when the live media worker can join with live meeting audio. Null if unreachable.</summary>
    public bool? LiveConfigured { get; set; }

    public LiveWorkerStatusDto? LiveWorker { get; set; }
}

public class LiveWorkerStatusDto
{
    public bool Attached { get; set; }
    public bool Established { get; set; }
    public bool Joining { get; set; }
    public Guid? MeetingId { get; set; }
    public Guid? LastMeetingId { get; set; }
    public string? LastCallState { get; set; }
}
