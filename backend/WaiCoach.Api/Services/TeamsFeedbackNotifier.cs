using System.Net.Http.Json;
using Microsoft.Extensions.Options;
using WaiCoach.Api.DTOs;
using WaiCoach.Api.Options;

namespace WaiCoach.Api.Services;

public interface ITeamsFeedbackNotifier
{
    Task SendAsync(
        string learnerEmail,
        FeedbackDto feedback,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Bridges the calling API to the existing Node/M365 Agents bot. The Node process owns the
/// authenticated Teams conversation and therefore is the correct process to send proactively.
/// </summary>
public sealed class TeamsFeedbackNotifier : ITeamsFeedbackNotifier
{
    private readonly HttpClient _httpClient;
    private readonly TeamsBotNotificationOptions _options;
    private readonly AppOptions _app;
    private readonly ILogger<TeamsFeedbackNotifier> _logger;

    public TeamsFeedbackNotifier(
        HttpClient httpClient,
        IOptions<TeamsBotNotificationOptions> options,
        IOptions<AppOptions> app,
        ILogger<TeamsFeedbackNotifier> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _app = app.Value;
        _logger = logger;
    }

    public async Task SendAsync(
        string learnerEmail,
        FeedbackDto feedback,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.Url))
        {
            _logger.LogWarning("Teams feedback delivery is disabled: TeamsBotNotification:Url is empty.");
            return;
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, _options.Url)
        {
            Content = JsonContent.Create(new
            {
                learnerEmail,
                sessionId = feedback.SessionId,
                feedback,
                feedbackUrl = _app.BuildFeedbackUrl(feedback.SessionId)
            })
        };

        if (!string.IsNullOrWhiteSpace(_options.Secret))
        {
            request.Headers.TryAddWithoutValidation("X-WAI-Coach-Secret", _options.Secret);
        }

        var response = await _httpClient.SendAsync(request, cancellationToken);
        if (response.IsSuccessStatusCode)
        {
            _logger.LogInformation(
                "Asked the Teams bot to post feedback for session {SessionId}",
                feedback.SessionId);
            return;
        }

        var detail = await response.Content.ReadAsStringAsync(cancellationToken);
        throw new InvalidOperationException(
            $"Teams bot feedback endpoint returned HTTP {(int)response.StatusCode}: {detail}");
    }
}
