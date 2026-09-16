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

    [Fact]
    public void ParseMediaStatus_CapturesGraphTerminateReason()
    {
        var status = LiveMediaWorkerNotifier.ParseMediaStatus("""
            {
              "configured": true,
              "attached": false,
              "established": false,
              "joining": false,
              "joinFinished": true,
              "lastMeetingId": "e5a7eb1b-1664-4ab0-8ed3-734fcd44e2a2",
              "lastCallState": "Terminated",
              "lastCallId": "0d004b80-3014-46a5-94fd-88846706882f",
              "lastTerminateReason": "Graph result 500/1203002: Server Internal Error. DiagCode: 500#1203002.@"
            }
            """);

        Assert.NotNull(status);
        Assert.Equal("0d004b80-3014-46a5-94fd-88846706882f", status.LastCallId);
        Assert.Equal("Terminated", status.LastCallState);
        Assert.Contains("1203002", status.LastTerminateReason);
        Assert.False(LiveMediaWorkerNotifier.InterpretJoinPoll(status, Guid.Parse("e5a7eb1b-1664-4ab0-8ed3-734fcd44e2a2")));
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
