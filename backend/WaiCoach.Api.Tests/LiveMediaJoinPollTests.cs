using WaiCoach.Api.Services;

namespace WaiCoach.Api.Tests;

public sealed class LiveMediaJoinPollTests
{
    private static readonly Guid MeetingId = Guid.Parse("4905960d-d80d-4e01-bf26-f244cbfa773c");

    [Fact]
    public void AttachedAndEstablished_IsSuccess()
    {
        var status = new LiveMediaWorkerNotifier.LiveMediaStatus(
            Configured: true,
            Attached: true,
            Established: true,
            Joining: false,
            JoinFinished: true,
            MeetingId: MeetingId,
            LastMeetingId: MeetingId);

        Assert.True(LiveMediaWorkerNotifier.InterpretJoinPoll(status, MeetingId));
    }

    [Fact]
    public void JoinFinishedWithoutSocket_IsFailure()
    {
        var status = new LiveMediaWorkerNotifier.LiveMediaStatus(
            Configured: true,
            Attached: false,
            Established: false,
            Joining: false,
            JoinFinished: true,
            MeetingId: null,
            LastMeetingId: MeetingId);

        Assert.False(LiveMediaWorkerNotifier.InterpretJoinPoll(status, MeetingId));
    }

    [Fact]
    public void StillJoining_KeepsWaiting()
    {
        var status = new LiveMediaWorkerNotifier.LiveMediaStatus(
            Configured: true,
            Attached: true,
            Established: false,
            Joining: true,
            JoinFinished: false,
            MeetingId: MeetingId,
            LastMeetingId: MeetingId);

        Assert.Null(LiveMediaWorkerNotifier.InterpretJoinPoll(status, MeetingId));
    }

    [Fact]
    public void PreviousMeetingFinished_DoesNotFailCurrentJoin()
    {
        var other = Guid.NewGuid();
        var status = new LiveMediaWorkerNotifier.LiveMediaStatus(
            Configured: true,
            Attached: false,
            Established: false,
            Joining: false,
            JoinFinished: true,
            MeetingId: null,
            LastMeetingId: other);

        Assert.Null(LiveMediaWorkerNotifier.InterpretJoinPoll(status, MeetingId));
    }
}

public sealed class MeetingVoiceCallMarkerTests
{
    [Fact]
    public void LiveWorkerMarker_IsRecognized()
    {
        Assert.True(MeetingVoiceCallService.IsLiveWorkerJoinMarker("live-worker"));
        Assert.True(MeetingVoiceCallService.IsLiveWorkerJoinMarker("LIVE-WORKER"));
        Assert.False(MeetingVoiceCallService.IsLiveWorkerJoinMarker(Guid.NewGuid().ToString("D")));
        Assert.False(MeetingVoiceCallService.IsLiveWorkerJoinMarker(null));
    }
}
