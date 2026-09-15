using Azure.Messaging;
using WaiCoach.Api.Entities;

namespace WaiCoach.Api.Services;

public interface IMeetingVoiceCallService
{
    bool IsEnabled { get; }

    Task<MeetingSchedule> ConnectAsync(
        Guid meetingId,
        bool force = false,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Rings the learner in Teams as a 1:1 call so the coach can both speak and listen.
    /// </summary>
    Task<MeetingSchedule> CallLearnerAsync(
        Guid meetingId,
        CancellationToken cancellationToken = default);

    Task HandleCallbackEventsAsync(IEnumerable<CloudEvent> events, CancellationToken cancellationToken = default);

    Task HandleGraphNotificationsAsync(
        string json,
        Guid? meetingId,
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
    /// Lets the calendar meeting admit the worker bot (lobby bypass).
    /// Does not hang up an existing Add AI join, so the coach stays in People.
    /// </summary>
    Task PrepareLiveWorkerJoinAsync(Guid meetingId, CancellationToken cancellationToken = default);
}
