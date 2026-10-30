using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WaiCoach.Api.Data;
using WaiCoach.Api.DTOs;
using WaiCoach.Api.Options;

namespace WaiCoach.Api.Services;

/// <summary>
/// Posts feedback and transcript into the scheduled Teams meeting chat via Microsoft Graph
/// delegated ChatMessage.Send. No Teams bot process is required.
/// </summary>
public sealed class TeamsMeetingChatNotifier : ITeamsMeetingChatNotifier
{
    private readonly IGraphCalendarService _graph;
    private readonly MicrosoftGraphOptions _graphOptions;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<TeamsMeetingChatNotifier> _logger;

    public TeamsMeetingChatNotifier(
        IGraphCalendarService graph,
        IOptions<MicrosoftGraphOptions> graphOptions,
        IServiceScopeFactory scopeFactory,
        ILogger<TeamsMeetingChatNotifier> logger)
    {
        _graph = graph;
        _graphOptions = graphOptions.Value;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    public async Task<TeamsMeetingChatDeliveryResult> SendAsync(
        PostMeetingFeedbackContext context,
        string webFeedbackUrl,
        string teamsFeedbackUrl,
        CancellationToken cancellationToken = default)
    {
        if (!_graphOptions.Enabled)
        {
            return new TeamsMeetingChatDeliveryResult(false, "Microsoft Graph is disabled.");
        }

        if (string.IsNullOrWhiteSpace(context.OrganizerUserEmail))
        {
            return new TeamsMeetingChatDeliveryResult(false, "Organizer email is required to post to meeting chat.");
        }

        var htmlMessages = new List<string>
        {
            MeetingChatHtmlBuilder.BuildFeedbackHtml(context, webFeedbackUrl, teamsFeedbackUrl)
        };

        // Always include the saved conversation. Call learner, Join live, and Complete used to
        // post the transcript only when the call id was still the live-worker marker, so a normal
        // completed call showed feedback alone.
        var transcriptLines = await LoadTranscriptLinesAsync(context.Feedback.SessionId, cancellationToken);
        htmlMessages.AddRange(
            MeetingChatHtmlBuilder.BuildTranscriptHtmlMessages(transcriptLines, context.ScenarioName));

        var result = await _graph.TryPostMeetingChatMessagesAsync(
            context.OrganizerUserEmail,
            context.OnlineMeetingId,
            context.JoinUrl,
            htmlMessages,
            cancellationToken);

        if (result.Success)
        {
            _logger.LogInformation(
                "Posted {Count} Graph meeting chat message(s) for session {SessionId}",
                result.MessagesPosted,
                context.Feedback.SessionId);
            return new TeamsMeetingChatDeliveryResult(true, null);
        }

        _logger.LogWarning(
            "Graph could not post to meeting chat for session {SessionId}. Reason: {Reason}",
            context.Feedback.SessionId,
            result.ErrorMessage ?? "unknown");
        return new TeamsMeetingChatDeliveryResult(false, result.ErrorMessage);
    }

    private async Task<IReadOnlyList<MessageDto>> LoadTranscriptLinesAsync(
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WaiCoachDbContext>();
        var messages = await db.ConversationMessages
            .AsNoTracking()
            .Where(m => m.SessionId == sessionId)
            .OrderBy(m => m.CreatedAt)
            .ToListAsync(cancellationToken);

        return messages.Select(m => m.ToDto()).ToList();
    }
}
