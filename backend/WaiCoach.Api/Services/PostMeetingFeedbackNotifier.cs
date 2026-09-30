using System.Net;
using System.Text;
using Microsoft.Extensions.Options;
using WaiCoach.Api.DTOs;
using WaiCoach.Api.Options;

namespace WaiCoach.Api.Services;

public sealed class PostMeetingFeedbackNotifier : IPostMeetingFeedbackNotifier
{
    private readonly ITeamsFeedbackNotifier _teamsNotifier;
    private readonly IGraphCalendarService _graph;
    private readonly MicrosoftGraphOptions _graphOptions;
    private readonly AppOptions _app;
    private readonly ILogger<PostMeetingFeedbackNotifier> _logger;

    public PostMeetingFeedbackNotifier(
        ITeamsFeedbackNotifier teamsNotifier,
        IGraphCalendarService graph,
        IOptions<MicrosoftGraphOptions> graphOptions,
        IOptions<AppOptions> app,
        ILogger<PostMeetingFeedbackNotifier> logger)
    {
        _teamsNotifier = teamsNotifier;
        _graph = graph;
        _graphOptions = graphOptions.Value;
        _app = app.Value;
        _logger = logger;
    }

    public async Task NotifyAsync(
        PostMeetingFeedbackContext context,
        CancellationToken cancellationToken = default)
    {
        var feedback = context.Feedback;
        var webFeedbackUrl = _app.BuildWebFeedbackUrl(feedback.SessionId);
        var teamsFeedbackUrl = _app.BuildFeedbackUrl(feedback.SessionId);

        _logger.LogInformation(
            "Post-meeting notify started for session {SessionId}. Recipients=[{Recipients}] meeting={MeetingTitle} graphEnabled={GraphEnabled}",
            feedback.SessionId,
            string.Join(", ", context.RecipientEmails),
            context.MeetingTitle ?? "(none)",
            _graphOptions.Enabled);

        await TryNotifyTeamsChatAsync(context, cancellationToken);
        await TrySendEmailAsync(context, webFeedbackUrl, teamsFeedbackUrl, cancellationToken);
        await TryPostMeetingChatAsync(context, webFeedbackUrl, teamsFeedbackUrl, cancellationToken);
    }

    private async Task TryNotifyTeamsChatAsync(
        PostMeetingFeedbackContext context,
        CancellationToken cancellationToken)
    {
        var primaryEmail = context.RecipientEmails.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(primaryEmail))
        {
            return;
        }

        try
        {
            await _teamsNotifier.SendAsync(primaryEmail, context.Feedback, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Feedback was saved but could not be posted to the learner Teams bot chat for session {SessionId}",
                context.Feedback.SessionId);
        }
    }

    private async Task TrySendEmailAsync(
        PostMeetingFeedbackContext context,
        string webFeedbackUrl,
        string teamsFeedbackUrl,
        CancellationToken cancellationToken)
    {
        if (!_graphOptions.Enabled || !_graphOptions.SendFeedbackEmail)
        {
            _logger.LogWarning(
                "Skipping feedback email for session {SessionId} (Graph enabled: {GraphEnabled}, SendFeedbackEmail: {SendEmail}).",
                context.Feedback.SessionId,
                _graphOptions.Enabled,
                _graphOptions.SendFeedbackEmail);
            return;
        }

        if (context.RecipientEmails.Count == 0)
        {
            _logger.LogWarning(
                "Skipping feedback email for session {SessionId}: no recipient emails.",
                context.Feedback.SessionId);
            return;
        }

        var fromEmail = FirstNonEmpty(_graphOptions.FeedbackMailFromUserEmail, context.OrganizerUserEmail);
        if (string.IsNullOrWhiteSpace(fromEmail))
        {
            _logger.LogWarning(
                "Skipping feedback email for session {SessionId}: set MicrosoftGraph:FeedbackMailFromUserEmail.",
                context.Feedback.SessionId);
            return;
        }

        var subject = BuildEmailSubject(context);
        var htmlBody = BuildEmailHtml(context, webFeedbackUrl, teamsFeedbackUrl);

        try
        {
            await _graph.SendFeedbackEmailAsync(
                fromEmail,
                context.RecipientEmails,
                subject,
                htmlBody,
                cancellationToken);
            _logger.LogInformation(
                "Sent feedback email for session {SessionId} to {Recipients}",
                context.Feedback.SessionId,
                string.Join(", ", context.RecipientEmails));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Feedback was saved but email could not be sent for session {SessionId}",
                context.Feedback.SessionId);
        }
    }

    private async Task TryPostMeetingChatAsync(
        PostMeetingFeedbackContext context,
        string webFeedbackUrl,
        string teamsFeedbackUrl,
        CancellationToken cancellationToken)
    {
        if (!_graphOptions.Enabled || !_graphOptions.PostFeedbackToMeetingChat)
        {
            _logger.LogInformation(
                "Skipping Teams meeting chat for session {SessionId} (Graph enabled: {GraphEnabled}, PostFeedbackToMeetingChat: {PostChat}).",
                context.Feedback.SessionId,
                _graphOptions.Enabled,
                _graphOptions.PostFeedbackToMeetingChat);
            return;
        }

        if (string.IsNullOrWhiteSpace(context.OrganizerUserEmail))
        {
            return;
        }

        var chatHtml = BuildMeetingChatHtml(context, webFeedbackUrl, teamsFeedbackUrl);

        try
        {
            var posted = await _graph.TryPostFeedbackToMeetingChatAsync(
                context.OrganizerUserEmail,
                context.OnlineMeetingId,
                context.JoinUrl,
                chatHtml,
                cancellationToken);

            if (posted)
            {
                _logger.LogInformation(
                    "Posted feedback link to Teams meeting chat for session {SessionId}",
                    context.Feedback.SessionId);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Feedback was saved but could not be posted to the Teams meeting chat for session {SessionId}",
                context.Feedback.SessionId);
        }
    }

    private static string BuildEmailSubject(PostMeetingFeedbackContext context)
    {
        var title = string.IsNullOrWhiteSpace(context.MeetingTitle)
            ? "Your WAI Coach session"
            : context.MeetingTitle.Trim();
        return $"WAI Coach feedback — {title}";
    }

    private static string BuildEmailHtml(
        PostMeetingFeedbackContext context,
        string webFeedbackUrl,
        string teamsFeedbackUrl)
    {
        var feedback = context.Feedback;
        var greeting = string.IsNullOrWhiteSpace(context.LearnerName)
            ? "Hello"
            : $"Hello {WebUtility.HtmlEncode(context.LearnerName)}";

        var sb = new StringBuilder();
        sb.Append("<html><body style=\"font-family:Segoe UI,Arial,sans-serif;line-height:1.5;\">");
        sb.Append($"<p>{greeting},</p>");
        sb.Append("<p>Your coaching session has ended. Here is your WAI Coach feedback summary:</p>");
        sb.Append("<ul>");
        if (!string.IsNullOrWhiteSpace(context.ScenarioName))
        {
            sb.Append($"<li><strong>Scenario:</strong> {WebUtility.HtmlEncode(context.ScenarioName)}</li>");
        }

        sb.Append($"<li><strong>Overall score:</strong> {feedback.OverallScore}/100</li>");
        sb.Append($"<li><strong>Customer sentiment:</strong> {WebUtility.HtmlEncode(feedback.CustomerSentiment)}</li>");
        sb.Append("</ul>");

        AppendBulletSection(sb, "Strengths", feedback.Strengths);
        AppendBulletSection(sb, "Improvements", feedback.Improvements);

        sb.Append("<p><strong>View your full scorecard:</strong></p>");
        sb.Append("<ul>");
        sb.Append($"<li><a href=\"{WebUtility.HtmlEncode(webFeedbackUrl)}\">Open feedback in browser</a></li>");
        sb.Append($"<li><a href=\"{WebUtility.HtmlEncode(teamsFeedbackUrl)}\">Open feedback in Microsoft Teams</a></li>");
        sb.Append("</ul>");
        sb.Append("<p>Thank you for practicing with WAI Coach.</p>");
        sb.Append("</body></html>");
        return sb.ToString();
    }

    private static string BuildMeetingChatHtml(
        PostMeetingFeedbackContext context,
        string webFeedbackUrl,
        string teamsFeedbackUrl)
    {
        var feedback = context.Feedback;
        var title = string.IsNullOrWhiteSpace(context.MeetingTitle)
            ? "your coaching session"
            : WebUtility.HtmlEncode(context.MeetingTitle);

        return
            $"<p><strong>WAI Coach feedback is ready</strong> for {title}.</p>" +
            $"<p>Score: <strong>{feedback.OverallScore}/100</strong> · Sentiment: {WebUtility.HtmlEncode(feedback.CustomerSentiment)}</p>" +
            $"<p><a href=\"{WebUtility.HtmlEncode(webFeedbackUrl)}\">View feedback in browser</a><br/>" +
            $"<a href=\"{WebUtility.HtmlEncode(teamsFeedbackUrl)}\">View feedback in Teams</a></p>";
    }

    private static void AppendBulletSection(StringBuilder sb, string heading, IReadOnlyList<string> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        sb.Append($"<p><strong>{WebUtility.HtmlEncode(heading)}:</strong></p><ul>");
        foreach (var item in items.Take(3))
        {
            sb.Append($"<li>{WebUtility.HtmlEncode(item)}</li>");
        }

        sb.Append("</ul>");
    }

    private static string? FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return null;
    }
}
