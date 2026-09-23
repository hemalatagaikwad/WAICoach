using Azure.Messaging;
using WaiCoach.Api.Entities;

namespace WaiCoach.Api.Services;

public interface IMeetingVoiceCallService
{
    bool IsEnabled { get; }

    /// <summary>True when this Graph call id is an in-progress 1:1 learner call that can listen.</summary>
    bool IsTwoWayPeerCall(string? callId);

    Task<MeetingSchedule> ConnectAsync(
        Guid meetingId,
        bool force = false,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Rings the learner in Teams as a 1:1 call so the coach can both speak and listen.
    /// </summary>
    Task<MeetingSchedule> CallLearnerAsync(
        Guid meetingId,
        CancellationToken cancellationToken = default,
        bool dropExistingJoin = true);

    Task HandleCallbackEventsAsync(IEnumerable<CloudEvent> events, CancellationToken cancellationToken = default);

    Task HandleGraphNotificationsAsync(
        string json,
        Guid? meetingId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Join live Graph hang-up arrives on the calling proxy, not ACS CallDisconnected.
    /// Generate feedback the same way Call learner does once that live call has ended.
    /// </summary>
    Task TryCompleteLiveJoinsFromCallingAsync(
        string? json,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Speaks text into the Teams meeting when the coach has joined the meeting
    /// linked to this practice session.
    /// </summary>
    Task SpeakForSessionAsync(
        Guid sessionId,
        string text,
        CancellationToken cancellationToken = default);

    Task HandleMediaAudioAsync(Guid meetingId, byte[] pcm, CancellationToken cancellationToken = default);

    Task TryConnectDueMeetingsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Lobby bypass, then hang up mute Add AI so the VM worker can hear and reply in the meeting.
    /// </summary>
    Task PrepareLiveWorkerJoinAsync(
        Guid meetingId,
        bool dropExistingJoin = true,
        CancellationToken cancellationToken = default);
}
