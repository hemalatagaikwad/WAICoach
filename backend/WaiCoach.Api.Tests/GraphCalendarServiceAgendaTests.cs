using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using WaiCoach.Api.Options;
using WaiCoach.Api.Services;

namespace WaiCoach.Api.Tests;

/// <summary>
/// Covers Requirement 3's "Calendar Invitation" rules: the agenda shows up in the Teams/Outlook
/// event body using safe HTML formatting, while existing invitees, the join link, and other
/// event metadata stay unchanged.
/// </summary>
public class GraphCalendarServiceAgendaTests
{
    [Fact]
    public async Task MultiLineAgenda_RendersAsBulletListInEventBody()
    {
        var handler = new GraphEventCaptureHandler();
        var sut = CreateSut(handler);

        await sut.CreateCalendarEventAsync(
            "organizer@example.com",
            "Coaching session",
            "Coaching session for scenario: Kickoff",
            DateTime.UtcNow.AddHours(1),
            agenda: "Review budget\nDiscuss timeline\nNext steps");

        var bodyHtml = ExtractEventBodyHtml(handler.EventRequestBody);
        Assert.Contains("<b>Agenda</b>", bodyHtml);
        Assert.Contains("<li>Review budget</li>", bodyHtml);
        Assert.Contains("<li>Discuss timeline</li>", bodyHtml);
        Assert.Contains("<li>Next steps</li>", bodyHtml);
    }

    [Fact]
    public async Task SingleLineAgenda_RendersAsParagraphNotList()
    {
        var handler = new GraphEventCaptureHandler();
        var sut = CreateSut(handler);

        await sut.CreateCalendarEventAsync(
            "organizer@example.com",
            "Coaching session",
            "Coaching session for scenario: Kickoff",
            DateTime.UtcNow.AddHours(1),
            agenda: "Discuss onboarding");

        var bodyHtml = ExtractEventBodyHtml(handler.EventRequestBody);
        Assert.Contains("<b>Agenda</b>", bodyHtml);
        Assert.DoesNotContain("<li>", bodyHtml);
        Assert.Contains("Discuss onboarding", bodyHtml);
    }

    [Fact]
    public async Task NoAgenda_OmitsAgendaSectionEntirely()
    {
        var handler = new GraphEventCaptureHandler();
        var sut = CreateSut(handler);

        await sut.CreateCalendarEventAsync(
            "organizer@example.com",
            "Coaching session",
            "Coaching session for scenario: Kickoff",
            DateTime.UtcNow.AddHours(1));

        var bodyHtml = ExtractEventBodyHtml(handler.EventRequestBody);
        Assert.DoesNotContain("<b>Agenda</b>", bodyHtml);
    }

    [Fact]
    public async Task AgendaWithHtml_IsEncodedNotInjected()
    {
        var handler = new GraphEventCaptureHandler();
        var sut = CreateSut(handler);

        await sut.CreateCalendarEventAsync(
            "organizer@example.com",
            "Coaching session",
            "Coaching session for scenario: Kickoff",
            DateTime.UtcNow.AddHours(1),
            agenda: "<script>alert('x')</script>");

        var bodyHtml = ExtractEventBodyHtml(handler.EventRequestBody);
        Assert.DoesNotContain("<script>", bodyHtml);
        Assert.Contains("&lt;script&gt;", bodyHtml);
    }

    /// <summary>
    /// The event body HTML is sent inside a JSON string, so System.Text.Json's default encoder
    /// escapes characters like &lt; and &amp; in the raw request bytes. Decode through JsonDocument
    /// (as Graph itself would) so assertions check the real HTML Graph will store, not the JSON
    /// wire encoding of it.
    /// </summary>
    private static string ExtractEventBodyHtml(string requestJson)
    {
        using var doc = JsonDocument.Parse(requestJson);
        return doc.RootElement.GetProperty("body").GetProperty("content").GetString() ?? string.Empty;
    }

    [Fact]
    public async Task Agenda_DoesNotRemoveExistingInviteesJoinLinkOrMetadata()
    {
        var handler = new GraphEventCaptureHandler();
        var sut = CreateSut(handler);

        await sut.CreateCalendarEventAsync(
            "organizer@example.com",
            "Coaching session",
            "Coaching session for scenario: Kickoff",
            DateTime.UtcNow.AddHours(1),
            attendeeEmail: "attendee@example.com",
            appJoinUrl: "https://app.example.com/join/1",
            participantName: "Learner One",
            durationMinutes: 45,
            participantEmail: "learner@example.com",
            agenda: "Discuss goals");

        Assert.Contains("attendee@example.com", handler.EventRequestBody);
        Assert.Contains("learner@example.com", handler.EventRequestBody);
        Assert.Contains("app.example.com/join/1", handler.EventRequestBody);
        Assert.Contains("\"isOnlineMeeting\":true", handler.EventRequestBody.Replace(" ", string.Empty));
        Assert.Contains("teamsForBusiness", handler.EventRequestBody);
    }

    private static GraphCalendarService CreateSut(GraphEventCaptureHandler handler)
    {
        return new GraphCalendarService(
            new HttpClient(handler),
            MsOptions.Create(new MicrosoftGraphOptions
            {
                Enabled = true,
                TenantId = "tenant",
                ClientId = "client",
                ClientSecret = "secret",
                DefaultMeetingDurationMinutes = 15
            }),
            NullLogger<GraphCalendarService>.Instance);
    }
}

/// <summary>Fakes the Graph token + create-event calls and captures the event request body.</summary>
internal sealed class GraphEventCaptureHandler : HttpMessageHandler
{
    public string EventRequestBody { get; private set; } = string.Empty;

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var url = request.RequestUri!.ToString();
        if (url.Contains("oauth2/v2.0/token", StringComparison.OrdinalIgnoreCase))
        {
            return JsonResponse("""{"access_token":"test-token","expires_in":3600}""");
        }

        if (url.Contains("/events", StringComparison.OrdinalIgnoreCase) && request.Method == HttpMethod.Post)
        {
            EventRequestBody = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            return JsonResponse("""{"id":"evt-1"}""");
        }

        return JsonResponse("{}");
    }

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };
}
