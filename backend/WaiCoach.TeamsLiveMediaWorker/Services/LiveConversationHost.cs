using Microsoft.Extensions.Options;
using WaiCoach.TeamsLiveMediaWorker.Clients;
using WaiCoach.TeamsLiveMediaWorker.Configuration;
using WaiCoach.TeamsLiveMediaWorker.Models;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

/// <summary>
/// Sends transcripts to existing PracticeSessionService / Conversation AI over HTTP. No new GPT engine.
/// </summary>
public sealed class LiveConversationHost : ILiveConversation
{
    private static readonly Guid DefaultUserId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly WaiCoachApiClient _api;
    private readonly TeamsMediaOptions _options;
    private readonly ILogger<LiveConversationHost> _logger;
    private Guid _sessionId;
    private Guid _boundMeetingId;

    public LiveConversationHost(
        WaiCoachApiClient api,
        IOptions<TeamsMediaOptions> options,
        ILogger<LiveConversationHost> logger)
    {
        _api = api;
        _options = options.Value;
        _logger = logger;
    }

    public Guid SessionId => _sessionId;

    public void BindToMeeting(Guid meetingId)
    {
        _boundMeetingId = meetingId;
        _sessionId = Guid.Empty;
    }

    public async Task AttachExistingMeetingSessionAsync(
        Guid meetingId,
        CancellationToken cancellationToken = default)
    {
        BindToMeeting(meetingId);
        var meeting = await _api.GetMeetingAsync(meetingId, cancellationToken);
        if (meeting?.SessionId is Guid existing && existing != Guid.Empty)
        {
            _sessionId = existing;
            _logger.LogInformation(
                "Phase 11 attached existing session {SessionId} for meeting {MeetingId}",
                _sessionId,
                meetingId);
        }
    }

    public async Task<ConversationTurnResult?> ReplyToTranscriptAsync(
        string transcript,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(transcript))
        {
            _logger.LogInformation("Phase 5 skipped: no transcript to send to Conversation AI.");
            return null;
        }

        var sessionId = await EnsureSessionAsync(cancellationToken);
        var turn = await _api.SendLearnerMessageAsync(sessionId, transcript.Trim(), cancellationToken);
        _logger.LogInformation(
            "Conversation AI reply for session {SessionId} ({Length} chars).",
            turn.SessionId,
            turn.AiText.Length);
        return turn;
    }

    public async Task<string?> GetOpeningLineAsync(CancellationToken cancellationToken = default)
    {
        if (_sessionId == Guid.Empty)
        {
            return null;
        }

        var snapshot = await _api.GetSessionAsync(_sessionId, cancellationToken);
        var opening = snapshot?.Messages
            .Where(m => string.Equals(m.SenderType, "AI", StringComparison.OrdinalIgnoreCase))
            .Select(m => m.Message)
            .LastOrDefault(text => !string.IsNullOrWhiteSpace(text));
        return string.IsNullOrWhiteSpace(opening) ? null : opening.Trim();
    }

    public async Task VerifyPersistedAsync(CancellationToken cancellationToken = default)
    {
        if (_sessionId == Guid.Empty)
        {
            _logger.LogInformation("Phase 9 skipped: no practice session was used.");
            return;
        }

        var snapshot = await _api.GetSessionAsync(_sessionId, cancellationToken);
        if (snapshot is null)
        {
            _logger.LogWarning("Phase 9: GET /api/sessions/{SessionId} returned nothing.", _sessionId);
            return;
        }

        _logger.LogInformation(
            "Phase 9 session {SessionId} is saved ({Status}) with {Count} messages.",
            snapshot.Id,
            snapshot.Status,
            snapshot.Messages.Count);

        foreach (var message in snapshot.Messages)
        {
            var preview = message.Message.Length <= 120
                ? message.Message
                : message.Message[..117] + "...";
            _logger.LogInformation("Phase 9 {Sender}: {Preview}", message.SenderType, preview);
        }
    }

    public async Task CompleteWithFeedbackAsync(CancellationToken cancellationToken = default)
    {
        if (_sessionId == Guid.Empty)
        {
            _logger.LogInformation("Phase 10 skipped: no practice session to complete.");
            await TryCompleteMeetingAsync(cancellationToken);
            return;
        }

        try
        {
            if (_boundMeetingId != Guid.Empty)
            {
                await _api.CompleteMeetingAsync(_boundMeetingId, cancellationToken);
            }
            else
            {
                await _api.CompleteSessionAsync(_sessionId, cancellationToken);
            }

            var stored = await _api.GetFeedbackAsync(_sessionId, cancellationToken);
            if (stored is null)
            {
                _logger.LogWarning(
                    "Meeting/session completed for {SessionId} but GET /feedback returned nothing. The learner may not have spoken.",
                    _sessionId);
                return;
            }

            _logger.LogInformation(
                "Feedback saved for session {SessionId}: score {Score}, sentiment {Sentiment}. Open /feedback/{FeedbackPath}",
                stored.SessionId,
                stored.OverallScore,
                stored.CustomerSentiment,
                stored.SessionId);

            foreach (var strength in stored.Strengths.Take(3))
            {
                _logger.LogInformation("Strength: {Strength}", strength);
            }

            foreach (var improvement in stored.Improvements.Take(3))
            {
                _logger.LogInformation("Improvement: {Improvement}", improvement);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Complete/feedback failed for session {SessionId}. The meeting may stay InProgress until End & get feedback is used.",
                _sessionId);
        }
    }

    private async Task TryCompleteMeetingAsync(CancellationToken cancellationToken)
    {
        if (_boundMeetingId == Guid.Empty)
        {
            return;
        }

        try
        {
            await _api.CompleteMeetingAsync(_boundMeetingId, cancellationToken);
            _logger.LogInformation("Meeting {MeetingId} marked completed after the live call ended.", _boundMeetingId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not mark meeting {MeetingId} completed.", _boundMeetingId);
        }
    }

    private async Task<Guid> EnsureSessionAsync(CancellationToken cancellationToken)
    {
        if (_sessionId != Guid.Empty)
        {
            return _sessionId;
        }

        if (_options.TestSessionId != Guid.Empty)
        {
            _sessionId = _options.TestSessionId;
            _logger.LogInformation("Using configured TestSessionId {SessionId}", _sessionId);
            return _sessionId;
        }

        var meetingId = _boundMeetingId != Guid.Empty ? _boundMeetingId : _options.TestMeetingId;
        if (meetingId != Guid.Empty)
        {
            var meeting = await _api.GetMeetingAsync(meetingId, cancellationToken)
                ?? throw new InvalidOperationException($"Meeting {meetingId} was not found.");

            if (meeting.SessionId is Guid existing && existing != Guid.Empty)
            {
                _sessionId = existing;
                _logger.LogInformation(
                    "Reusing meeting {MeetingId} session {SessionId}",
                    meeting.Id,
                    _sessionId);
                return _sessionId;
            }

            throw new InvalidOperationException(
                $"Meeting {meetingId} has no practice session yet. Click Join live in the app first; the worker does not start meetings on its own.");
        }

        var scenarioId = _options.TestScenarioId != Guid.Empty
            ? _options.TestScenarioId
            : await _api.GetFirstScenarioIdAsync(cancellationToken)
              ?? throw new InvalidOperationException("No scenarios found. Create a scenario in admin, then rerun the worker.");

        var userId = _options.TestUserId != Guid.Empty ? _options.TestUserId : DefaultUserId;
        _sessionId = await _api.CreateSessionAsync(scenarioId, userId, cancellationToken);
        _logger.LogInformation(
            "Created practice session {SessionId} for scenario {ScenarioId}",
            _sessionId,
            scenarioId);
        return _sessionId;
    }
}
