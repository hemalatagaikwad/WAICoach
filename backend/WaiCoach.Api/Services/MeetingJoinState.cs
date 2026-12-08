namespace WaiCoach.Api.Services;

/// <summary>
/// One learner-facing state for a meeting's live join, derived from fields already stored on the meeting.
/// The frontend can use this instead of inferring state from the call marker and flags.
/// </summary>
public static class MeetingJoinState
{
    public const string NotJoined = "NotJoined";
    public const string SessionStarted = "SessionStarted";
    public const string InMeeting = "InMeeting";
    public const string LiveAudio = "LiveAudio";
    public const string OneToOneCall = "OneToOneCall";
    public const string Ended = "Ended";

    // Real stages for GET /api/meetings/{id}/join-status.
    public const string StageNotJoined = "not-joined";
    public const string StageStartingCoachSession = "starting-coach-session";
    public const string StageConnectingLiveAudio = "connecting-live-audio";
    public const string StageStartingOneToOneCall = "starting-one-to-one-call";
    public const string StageLiveAudioAttached = "live-audio-attached";
    public const string StageInMeeting = "in-meeting";
    public const string StageOneToOneCall = "one-to-one-call";
    public const string StageEnded = "ended";

    public static string Resolve(string? status, string? acsCallConnectionId, bool twoWayPeerCall)
    {
        if (string.Equals(status, "Completed", StringComparison.OrdinalIgnoreCase))
        {
            return Ended;
        }

        if (twoWayPeerCall)
        {
            return OneToOneCall;
        }

        if (MeetingVoiceCallService.IsLiveWorkerJoinMarker(acsCallConnectionId))
        {
            return LiveAudio;
        }

        if (!string.IsNullOrWhiteSpace(acsCallConnectionId))
        {
            return InMeeting;
        }

        if (string.Equals(status, "InProgress", StringComparison.OrdinalIgnoreCase))
        {
            return SessionStarted;
        }

        return NotJoined;
    }
}
