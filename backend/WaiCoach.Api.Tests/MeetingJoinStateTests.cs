using WaiCoach.Api.Services;
using Xunit;

namespace WaiCoach.Api.Tests;

public class MeetingJoinStateTests
{
    [Theory]
    [InlineData("Completed", null, false, MeetingJoinState.Ended)]
    [InlineData("completed", "live-worker", true, MeetingJoinState.Ended)]
    [InlineData("InProgress", "some-call", true, MeetingJoinState.OneToOneCall)]
    [InlineData("Scheduled", "live-worker", false, MeetingJoinState.LiveAudio)]
    [InlineData("InProgress", "graph-call-id", false, MeetingJoinState.InMeeting)]
    [InlineData("InProgress", null, false, MeetingJoinState.SessionStarted)]
    [InlineData("Scheduled", null, false, MeetingJoinState.NotJoined)]
    [InlineData(null, null, false, MeetingJoinState.NotJoined)]
    public void Resolve_DerivesStateFromStoredFields(
        string? status,
        string? callId,
        bool twoWayPeerCall,
        string expected)
    {
        Assert.Equal(expected, MeetingJoinState.Resolve(status, callId, twoWayPeerCall));
    }
}

public class MeetingJoinGateTests
{
    [Fact]
    public void TryEnter_SecondCallForSameMeetingIsRejectedUntilReleased()
    {
        var gate = new MeetingJoinGate();
        var meetingId = Guid.NewGuid();

        var first = gate.TryEnter(meetingId);
        Assert.NotNull(first);
        Assert.Null(gate.TryEnter(meetingId));

        first!.Dispose();
        Assert.NotNull(gate.TryEnter(meetingId));
    }

    [Fact]
    public void TryEnter_DifferentMeetingsDoNotBlockEachOther()
    {
        var gate = new MeetingJoinGate();

        using var first = gate.TryEnter(Guid.NewGuid());
        using var second = gate.TryEnter(Guid.NewGuid());

        Assert.NotNull(first);
        Assert.NotNull(second);
    }

    [Fact]
    public void IsJoining_RefersToActiveGateEntryOnly()
    {
        var gate = new MeetingJoinGate();
        var meetingId = Guid.NewGuid();

        Assert.False(gate.IsJoining(meetingId));
        using var entered = gate.TryEnter(meetingId);
        Assert.True(gate.IsJoining(meetingId));

        entered!.Dispose();
        Assert.False(gate.IsJoining(meetingId));
    }

    [Fact]
    public void Dispose_CalledTwice_DoesNotReleaseAnotherJoinsLock()
    {
        var gate = new MeetingJoinGate();
        var meetingId = Guid.NewGuid();

        var first = gate.TryEnter(meetingId);
        first!.Dispose();
        var second = gate.TryEnter(meetingId);
        Assert.NotNull(second);

        // A stale second Dispose on the first releaser must not free the second join's lock.
        first.Dispose();
        Assert.Null(gate.TryEnter(meetingId));

        second!.Dispose();
    }
}
