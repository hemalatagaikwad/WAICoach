using Azure.Messaging;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using WaiCoach.Api.Controllers;
using WaiCoach.Api.Data;
using WaiCoach.Api.DTOs;
using WaiCoach.Api.Entities;
using WaiCoach.Api.Options;
using WaiCoach.Api.Services;

namespace WaiCoach.Api.Tests;

public class MeetingSchedulesControllerTests
{
    // Computed at call time (not a fixed value) so date comparisons against the controller's
    // real DateTime.UtcNow calls stay correct no matter when the test suite actually runs.
    private static DateTime Now => DateTime.UtcNow;

    [Fact]
    public async Task Create_ReportsScheduledEndFromScenarioDuration()
    {
        using var db = CreateDb();
        var (scenario, user) = await SeedScenarioAndUserAsync(db);
        scenario.DurationMinutes = 30;
        await db.SaveChangesAsync();
        var controller = CreateController(db, new FakeGraphCalendarService());

        var request = new ScheduleMeetingRequest
        {
            Title = "Kickoff coaching",
            ScheduledAt = Now.AddHours(2),
            ScenarioId = scenario.Id,
            UserId = user.Id,
        };

        var result = await controller.Create(request, CancellationToken.None);

        var created = Assert.IsType<CreatedAtActionResult>(result.Result);
        var dto = Assert.IsType<MeetingScheduleDto>(created.Value);
        Assert.Equal(dto.ScheduledAt.AddMinutes(30), dto.ScheduledEndAt);
    }

    [Fact]
    public async Task Create_WithoutScenarioDuration_UsesCalendarDefault()
    {
        using var db = CreateDb();
        var (scenario, user) = await SeedScenarioAndUserAsync(db);
        scenario.DurationMinutes = null;
        await db.SaveChangesAsync();
        var controller = CreateController(db, new FakeGraphCalendarService());

        var request = new ScheduleMeetingRequest
        {
            Title = "Kickoff coaching",
            ScheduledAt = Now.AddHours(2),
            ScenarioId = scenario.Id,
            UserId = user.Id,
        };

        var result = await controller.Create(request, CancellationToken.None);

        var created = Assert.IsType<CreatedAtActionResult>(result.Result);
        var dto = Assert.IsType<MeetingScheduleDto>(created.Value);
        Assert.Equal(dto.ScheduledAt.AddMinutes(15), dto.ScheduledEndAt);
    }

    [Fact]
    public async Task Create_WithAgenda_PersistsAgendaAndSendsItToCalendar()
    {
        using var db = CreateDb();
        var (scenario, user) = await SeedScenarioAndUserAsync(db);
        var calendar = new FakeGraphCalendarService();
        var controller = CreateController(db, calendar);

        var request = new ScheduleMeetingRequest
        {
            Title = "Kickoff coaching",
            ScheduledAt = Now.AddHours(2),
            ScenarioId = scenario.Id,
            UserId = user.Id,
            Agenda = "Review Q3 budget\nDiscuss timeline risks\nConfirm next steps"
        };

        var result = await controller.Create(request, CancellationToken.None);

        var created = Assert.IsType<CreatedAtActionResult>(result.Result);
        var dto = Assert.IsType<MeetingScheduleDto>(created.Value);
        Assert.Equal(request.Agenda, dto.Agenda);

        var saved = await db.MeetingSchedules.SingleAsync(m => m.Id == dto.Id);
        Assert.Equal(request.Agenda, saved.Agenda);

        var call = Assert.Single(calendar.CreateCalls);
        Assert.Equal(request.Agenda, call.Agenda);
    }

    [Fact]
    public async Task Create_WithoutAgenda_PersistsNullAndPreservesExistingBehavior()
    {
        using var db = CreateDb();
        var (scenario, user) = await SeedScenarioAndUserAsync(db);
        var calendar = new FakeGraphCalendarService();
        var controller = CreateController(db, calendar);

        var request = new ScheduleMeetingRequest
        {
            Title = "Kickoff coaching",
            ScheduledAt = Now.AddHours(2),
            ScenarioId = scenario.Id,
            UserId = user.Id,
        };

        var result = await controller.Create(request, CancellationToken.None);

        var created = Assert.IsType<CreatedAtActionResult>(result.Result);
        var dto = Assert.IsType<MeetingScheduleDto>(created.Value);
        Assert.Null(dto.Agenda);

        var call = Assert.Single(calendar.CreateCalls);
        Assert.Null(call.Agenda);
    }

    [Fact]
    public async Task Create_WithWhitespaceAgenda_NormalizesToNull()
    {
        using var db = CreateDb();
        var (scenario, user) = await SeedScenarioAndUserAsync(db);
        var controller = CreateController(db, new FakeGraphCalendarService());

        var request = new ScheduleMeetingRequest
        {
            Title = "Kickoff coaching",
            ScheduledAt = Now.AddHours(2),
            ScenarioId = scenario.Id,
            UserId = user.Id,
            Agenda = "   \n  "
        };

        var result = await controller.Create(request, CancellationToken.None);

        var created = Assert.IsType<CreatedAtActionResult>(result.Result);
        var dto = Assert.IsType<MeetingScheduleDto>(created.Value);
        Assert.Null(dto.Agenda);
    }

    [Fact]
    public async Task Reschedule_EligibleMeeting_UpdatesDatabaseAndExistingCalendarEvent()
    {
        using var db = CreateDb();
        var (scenario, user) = await SeedScenarioAndUserAsync(db);
        var meeting = await SeedMeetingAsync(db, scenario, user, status: "Scheduled", calendarEventId: "evt-1", organizerEmail: user.Email);
        var calendar = new FakeGraphCalendarService();
        var controller = CreateController(db, calendar);

        var newTime = Now.AddDays(1);
        var result = await controller.Reschedule(meeting.Id, new RescheduleMeetingRequest { ScheduledAt = newTime }, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var dto = Assert.IsType<MeetingScheduleDto>(ok.Value);
        Assert.Equal(newTime, dto.ScheduledAt);

        var saved = await db.MeetingSchedules.AsNoTracking().SingleAsync(m => m.Id == meeting.Id);
        Assert.Equal(newTime, saved.ScheduledAt);

        // Updates the existing event instead of creating a new one.
        Assert.Empty(calendar.CreateCalls);
        var updateCall = Assert.Single(calendar.UpdateCalls);
        Assert.Equal("evt-1", updateCall.EventId);
    }

    [Fact]
    public async Task Reschedule_RejectsPastDateTime()
    {
        using var db = CreateDb();
        var (scenario, user) = await SeedScenarioAndUserAsync(db);
        var meeting = await SeedMeetingAsync(db, scenario, user, status: "Scheduled");
        var controller = CreateController(db, new FakeGraphCalendarService());

        var result = await controller.Reschedule(
            meeting.Id,
            new RescheduleMeetingRequest { ScheduledAt = Now.AddHours(-1) },
            CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Theory]
    [InlineData("Completed")]
    [InlineData("Cancelled")]
    public async Task Reschedule_RejectsCompletedOrCancelledMeetings(string status)
    {
        using var db = CreateDb();
        var (scenario, user) = await SeedScenarioAndUserAsync(db);
        var meeting = await SeedMeetingAsync(db, scenario, user, status: status);
        var controller = CreateController(db, new FakeGraphCalendarService());

        var result = await controller.Reschedule(
            meeting.Id,
            new RescheduleMeetingRequest { ScheduledAt = Now.AddDays(1) },
            CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task Reschedule_WhenGraphUpdateFails_ReturnsBadGatewayAndDoesNotChangeTime()
    {
        using var db = CreateDb();
        var (scenario, user) = await SeedScenarioAndUserAsync(db);
        var meeting = await SeedMeetingAsync(db, scenario, user, status: "Scheduled", calendarEventId: "evt-1", organizerEmail: user.Email);
        var calendar = new FakeGraphCalendarService
        {
            UpdateResult = CalendarTimeUpdateResult.Failed("Graph is down.")
        };
        var controller = CreateController(db, calendar);

        var result = await controller.Reschedule(
            meeting.Id,
            new RescheduleMeetingRequest { ScheduledAt = Now.AddDays(1) },
            CancellationToken.None);

        var status = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status502BadGateway, status.StatusCode);

        var saved = await db.MeetingSchedules.AsNoTracking().SingleAsync(m => m.Id == meeting.Id);
        Assert.Equal(meeting.ScheduledAt, saved.ScheduledAt);
    }

    [Fact]
    public async Task Reschedule_MissingCalendarEventId_StillUpdatesTimeWithoutCallingGraphCreate()
    {
        using var db = CreateDb();
        var (scenario, user) = await SeedScenarioAndUserAsync(db);
        // No CalendarEventId stored (e.g. Graph was unavailable when the meeting was created).
        var meeting = await SeedMeetingAsync(db, scenario, user, status: "Scheduled", calendarEventId: null, organizerEmail: user.Email);
        var calendar = new FakeGraphCalendarService
        {
            UpdateResult = CalendarTimeUpdateResult.NotLinked()
        };
        var controller = CreateController(db, calendar);

        var newTime = Now.AddDays(1);
        var result = await controller.Reschedule(meeting.Id, new RescheduleMeetingRequest { ScheduledAt = newTime }, CancellationToken.None);

        Assert.IsType<OkObjectResult>(result.Result);
        var saved = await db.MeetingSchedules.AsNoTracking().SingleAsync(m => m.Id == meeting.Id);
        Assert.Equal(newTime, saved.ScheduledAt);
        Assert.Empty(calendar.CreateCalls);
    }

    [Fact]
    public async Task Reschedule_CalendarEventPresentButNoOrganizerMailbox_ReturnsBadRequest()
    {
        using var db = CreateDb();
        var (scenario, user) = await SeedScenarioAndUserAsync(db);
        user.Email = string.Empty;
        var meeting = await SeedMeetingAsync(db, scenario, user, status: "Scheduled", calendarEventId: "evt-1", organizerEmail: null);
        var controller = CreateController(db, new FakeGraphCalendarService());

        var result = await controller.Reschedule(
            meeting.Id,
            new RescheduleMeetingRequest { ScheduledAt = Now.AddDays(1) },
            CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task JoinMeeting_DifferentLearner_IsForbidden()
    {
        using var db = CreateDb();
        var (scenario, owner) = await SeedScenarioAndUserAsync(db);
        var otherUser = new User { Id = Guid.NewGuid(), Name = "Other", Email = "other@example.com", Role = "Learner" };
        db.Users.Add(otherUser);
        await db.SaveChangesAsync();

        var meeting = await SeedMeetingAsync(db, scenario, owner, status: "Scheduled");
        var controller = CreateController(db, new FakeGraphCalendarService());
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext()
        };

        var result = await controller.JoinMeeting(meeting.Id, otherUser.Id, CancellationToken.None);

        var forbidden = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task JoinLive_WhenJoinAlreadyRunning_ReturnsConflictWithoutStartingAnotherJoin()
    {
        using var db = CreateDb();
        var (scenario, owner) = await SeedScenarioAndUserAsync(db);
        var meeting = await SeedMeetingAsync(db, scenario, owner, status: "Scheduled");
        var gate = new MeetingJoinGate();
        using var inFlight = gate.TryEnter(meeting.Id);
        var controller = CreateController(db, new FakeGraphCalendarService(), gate);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext()
        };

        var result = await controller.JoinLive(meeting.Id, CancellationToken.None);

        var conflict = Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status409Conflict, conflict.StatusCode);
        // The gate entry belongs to the test, so the meeting must still be locked afterwards.
        Assert.Null(gate.TryEnter(meeting.Id));
    }

    [Fact]
    public async Task JoinLive_CompletedMeeting_ReturnsEndedJoinState()
    {
        using var db = CreateDb();
        var (scenario, owner) = await SeedScenarioAndUserAsync(db);
        var meeting = await SeedMeetingAsync(db, scenario, owner, status: "Completed");
        var controller = CreateController(db, new FakeGraphCalendarService());
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext()
        };

        var result = await controller.JoinLive(meeting.Id, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var dto = Assert.IsType<MeetingScheduleDto>(ok.Value);
        Assert.Equal(MeetingJoinState.Ended, dto.JoinState);
    }

    [Fact]
    public async Task JoinStatus_ScheduledMeeting_ReturnsNotJoinedStage()
    {
        using var db = CreateDb();
        var (scenario, owner) = await SeedScenarioAndUserAsync(db);
        var meeting = await SeedMeetingAsync(db, scenario, owner, status: "Scheduled");
        var controller = CreateController(db, new FakeGraphCalendarService());
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };

        var result = await controller.GetJoinStatus(meeting.Id, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var dto = Assert.IsType<JoinStatusDto>(ok.Value);
        Assert.Equal(MeetingJoinState.StageNotJoined, dto.Stage);
        Assert.False(dto.JoinInProgress);
        Assert.Equal(MeetingJoinState.NotJoined, dto.Meeting.JoinState);
    }

    [Fact]
    public async Task JoinStatus_WhileJoinRunning_ReportsJoinInProgress()
    {
        using var db = CreateDb();
        var (scenario, owner) = await SeedScenarioAndUserAsync(db);
        var meeting = await SeedMeetingAsync(db, scenario, owner, status: "Scheduled");
        var gate = new MeetingJoinGate();
        using var inFlight = gate.TryEnter(meeting.Id);
        var controller = CreateController(db, new FakeGraphCalendarService(), gate);
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };

        var result = await controller.GetJoinStatus(meeting.Id, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var dto = Assert.IsType<JoinStatusDto>(ok.Value);
        Assert.True(dto.JoinInProgress);
    }

    [Fact]
    public async Task JoinStatus_MissingMeeting_ReturnsNotFound()
    {
        using var db = CreateDb();
        var controller = CreateController(db, new FakeGraphCalendarService());
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };

        var result = await controller.GetJoinStatus(Guid.NewGuid(), CancellationToken.None);

        Assert.IsType<NotFoundObjectResult>(result.Result);
    }

    private static WaiCoachDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<WaiCoachDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new WaiCoachDbContext(options);
    }

    private static async Task<(Scenario Scenario, User User)> SeedScenarioAndUserAsync(WaiCoachDbContext db)
    {
        var scenario = new Scenario
        {
            Id = Guid.NewGuid(),
            Role = "Project Manager",
            Name = "Kickoff",
            Objective = "Build trust",
            Difficulty = "Green",
            PersonaName = "John Smith",
            PersonaRole = "VP",
            PersonaDescription = "Patient",
            SystemPrompt = "Keep replies short.",
            GoldenRules = "[]",
            Status = "Active",
            DurationMinutes = 30
        };
        var user = new User
        {
            Id = Guid.NewGuid(),
            Name = "Learner One",
            Email = "learner.one@example.com",
            Role = "Project Manager"
        };

        db.Scenarios.Add(scenario);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return (scenario, user);
    }

    private static async Task<MeetingSchedule> SeedMeetingAsync(
        WaiCoachDbContext db,
        Scenario scenario,
        User user,
        string status,
        string? calendarEventId = null,
        string? organizerEmail = "organizer")
    {
        var meeting = new MeetingSchedule
        {
            Id = Guid.NewGuid(),
            Title = "Coaching session",
            ScheduledAt = Now.AddHours(3),
            ScenarioId = scenario.Id,
            UserId = user.Id,
            Status = status,
            CalendarEventId = calendarEventId,
            OrganizerEmail = organizerEmail,
            CreatedAt = Now
        };
        db.MeetingSchedules.Add(meeting);
        await db.SaveChangesAsync();
        return meeting;
    }

    [Fact]
    public async Task CompleteMeeting_WhileLiveWorkerIsInTeams_AsksWorkerToLeaveTheMeeting()
    {
        using var db = CreateDb();
        var (scenario, user) = await SeedScenarioAndUserAsync(db);
        var meeting = await SeedActiveMeetingWithSessionAsync(db, scenario, user, MeetingVoiceCallService.LiveWorkerJoinMarker);
        var worker = new RecordingLiveMediaWorkerNotifier();
        var controller = CreateController(db, new FakeGraphCalendarService(), liveWorker: worker);

        var result = await controller.CompleteMeeting(meeting.Id, CancellationToken.None);

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal(new[] { meeting.Id }, worker.HangUpRequests);
        var saved = await db.MeetingSchedules.AsNoTracking().SingleAsync(m => m.Id == meeting.Id);
        Assert.Equal("Completed", saved.Status);
    }

    [Fact]
    public async Task CompleteMeeting_WhileGraphCallIsAttached_HangsUpThatCall()
    {
        using var db = CreateDb();
        var (scenario, user) = await SeedScenarioAndUserAsync(db);
        var meeting = await SeedActiveMeetingWithSessionAsync(db, scenario, user, "graph-call-1");
        var calendar = new FakeGraphCalendarService();
        var controller = CreateController(db, calendar);

        var result = await controller.CompleteMeeting(meeting.Id, CancellationToken.None);

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal(new[] { "graph-call-1" }, calendar.HangUpCalls);
    }

    private static async Task<MeetingSchedule> SeedActiveMeetingWithSessionAsync(
        WaiCoachDbContext db,
        Scenario scenario,
        User user,
        string callConnectionId)
    {
        var meeting = await SeedMeetingAsync(db, scenario, user, status: "InProgress");
        var session = new PracticeSession
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            ScenarioId = scenario.Id,
            StartedAt = Now,
            Status = "InProgress"
        };
        db.PracticeSessions.Add(session);
        meeting.SessionId = session.Id;
        meeting.AcsCallConnectionId = callConnectionId;
        await db.SaveChangesAsync();
        return meeting;
    }

    private static MeetingSchedulesController CreateController(
        WaiCoachDbContext db,
        IGraphCalendarService calendar,
        IMeetingJoinGate? joinGate = null,
        ILiveMediaWorkerNotifier? liveWorker = null)
    {
        return new MeetingSchedulesController(
            db,
            calendar,
            new FakeNotImplementedPracticeSessionService(),
            new FakeNotImplementedVoiceCallService(),
            new FakeNotImplementedFeedbackNotifier(),
            liveWorker ?? new FakeNotImplementedLiveMediaWorkerNotifier(),
            MsOptions.Create(new AppOptions()),
            MsOptions.Create(new MicrosoftGraphOptions()),
            NullLogger<MeetingSchedulesController>.Instance,
            joinGate ?? new MeetingJoinGate());
    }
}

/// <summary>
/// Records calls and returns configurable results for the Microsoft Graph calendar calls the
/// controller makes. Everything not needed by the Create/Reschedule tests throws, so a test
/// fails loudly if the controller starts depending on more of this surface.
/// </summary>
internal sealed class FakeGraphCalendarService : IGraphCalendarService
{
    public List<(string UserEmail, string Title, string? Agenda)> CreateCalls { get; } = new();
    public List<(string UserEmail, string? EventId, DateTime ScheduledAt)> UpdateCalls { get; } = new();
    public CalendarEventResult CreateResult { get; set; } = new() { EventId = "evt-created" };
    public CalendarTimeUpdateResult UpdateResult { get; set; } = CalendarTimeUpdateResult.Updated();
    public List<string> HangUpCalls { get; } = new();

    public Task<CalendarEventResult> CreateCalendarEventAsync(
        string userEmail,
        string title,
        string description,
        DateTime scheduledAt,
        string? attendeeEmail = null,
        string? appJoinUrl = null,
        string? participantName = null,
        int? durationMinutes = null,
        string? participantEmail = null,
        string? agenda = null,
        CancellationToken cancellationToken = default)
    {
        CreateCalls.Add((userEmail, title, agenda));
        return Task.FromResult(CreateResult);
    }

    public Task<CalendarTimeUpdateResult> UpdateCalendarEventTimeAsync(
        string userEmail,
        string? eventId,
        DateTime scheduledAt,
        int? durationMinutes = null,
        CancellationToken cancellationToken = default)
    {
        UpdateCalls.Add((userEmail, eventId, scheduledAt));
        return Task.FromResult(UpdateResult);
    }

    public Task<string> GetUserObjectIdByEmailAsync(string email, CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    public Task<TeamsMeetingJoinInfo> GetOnlineMeetingJoinInfoAsync(string userEmail, string? onlineMeetingId, string? joinUrl, CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    public Task TryAllowEveryoneToBypassLobbyAsync(string userEmail, string onlineMeetingId, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task<string> JoinTeamsMeetingAsync(TeamsMeetingJoinInfo info, string callbackUri, CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    public Task<string> StartOneOnOneCallAsync(string targetUserObjectId, string callbackUri, CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    public Task PlayCallPromptAsync(string callId, string mediaUri, string clientContext, CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    public Task TryUnmuteCallAsync(string callId, string clientContext, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task<bool?> HasHumanParticipantAsync(string callId, CancellationToken cancellationToken = default)
        => Task.FromResult<bool?>(true);

    public Task StartCallRecordingAsync(string callId, string clientContext, CancellationToken cancellationToken = default, string? playMediaUri = null)
        => throw new NotImplementedException();

    public Task HangUpCallAsync(string callId, CancellationToken cancellationToken = default)
    {
        HangUpCalls.Add(callId);
        return Task.CompletedTask;
    }

    public Task<byte[]?> DownloadRecordingAsync(string location, string? accessToken, CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    public Task SendFeedbackEmailAsync(string fromUserEmail, IEnumerable<string> recipientEmails, string subject, string htmlBody, CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    public Task<GraphMeetingChatPostResult> TryPostMeetingChatMessagesAsync(string organizerUserEmail, string? onlineMeetingId, string? joinUrl, IReadOnlyList<string> htmlMessages, CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    public Task<bool> TryInstallBotInMeetingChatAsync(string teamsAppId, string threadId, CancellationToken cancellationToken = default)
        => Task.FromResult(false);
}

internal sealed class FakeNotImplementedPracticeSessionService : IPracticeSessionService
{
    public Task<PracticeSession> CreateWithOpeningAsync(Guid userId, Scenario scenario, CancellationToken cancellationToken = default, bool spokenTurn = false, string? agenda = null)
        => throw new NotImplementedException();

    public Task EnsureOpeningMessageAsync(PracticeSession session, Scenario scenario, CancellationToken cancellationToken = default, bool spokenTurn = false, string? agenda = null)
        => throw new NotImplementedException();

    public Task<FeedbackDto> CompleteWithFeedbackAsync(PracticeSession session, CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    public Task IngestTranscriptAsync(PracticeSession session, IngestTranscriptRequest request, CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    public Task<(ConversationMessage UserMessage, ConversationMessage AiMessage)> ReplyToUserAsync(PracticeSession session, string userText, CancellationToken cancellationToken = default, bool spokenTurn = false, string? agenda = null)
        => throw new NotImplementedException();
}

internal sealed class FakeNotImplementedVoiceCallService : IMeetingVoiceCallService
{
    public bool IsEnabled => false;

    public bool IsTwoWayPeerCall(string? callId) => false;

    public Task<MeetingSchedule> ConnectAsync(Guid meetingId, bool force = false, CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    public Task<MeetingSchedule> CallLearnerAsync(Guid meetingId, CancellationToken cancellationToken = default, bool dropExistingJoin = true)
        => throw new NotImplementedException();

    public Task HandleCallbackEventsAsync(IEnumerable<CloudEvent> events, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task HandleGraphNotificationsAsync(string json, Guid? meetingId, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task TryCompleteLiveJoinsFromCallingAsync(string? json, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task SpeakForSessionAsync(Guid sessionId, string text, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task HandleMediaAudioAsync(Guid meetingId, byte[] pcm, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task TryConnectDueMeetingsAsync(CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task PrepareLiveWorkerJoinAsync(Guid meetingId, bool dropExistingJoin = true, CancellationToken cancellationToken = default)
        => Task.CompletedTask;
}

internal sealed class FakeNotImplementedFeedbackNotifier : IPostMeetingFeedbackNotifier
{
    public Task NotifyAsync(PostMeetingFeedbackContext context, CancellationToken cancellationToken = default)
        => Task.CompletedTask;
}

internal sealed class FakeNotImplementedLiveMediaWorkerNotifier : ILiveMediaWorkerNotifier
{
    public Task<bool> NotifyJoinAsync(Guid meetingId, CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    public Task<bool?> IsLiveMediaConfiguredAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<bool?>(false);

    public Task<LiveJoinWaitResult> WaitUntilMediaAttachedAsync(Guid meetingId, TimeSpan timeout, CancellationToken cancellationToken = default)
        => Task.FromResult(new LiveJoinWaitResult(false));

    public Task<LiveMediaSnapshot?> GetSnapshotAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<LiveMediaSnapshot?>(null);

    public Task<bool> RequestHangUpAsync(Guid meetingId, CancellationToken cancellationToken = default)
        => Task.FromResult(false);
}

internal sealed class RecordingLiveMediaWorkerNotifier : ILiveMediaWorkerNotifier
{
    public List<Guid> HangUpRequests { get; } = new();

    public Task<bool> NotifyJoinAsync(Guid meetingId, CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    public Task<bool?> IsLiveMediaConfiguredAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<bool?>(false);

    public Task<LiveJoinWaitResult> WaitUntilMediaAttachedAsync(Guid meetingId, TimeSpan timeout, CancellationToken cancellationToken = default)
        => Task.FromResult(new LiveJoinWaitResult(false));

    public Task<LiveMediaSnapshot?> GetSnapshotAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<LiveMediaSnapshot?>(null);

    public Task<bool> RequestHangUpAsync(Guid meetingId, CancellationToken cancellationToken = default)
    {
        HangUpRequests.Add(meetingId);
        return Task.FromResult(true);
    }
}
