using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using WaiCoach.Api.Data;
using WaiCoach.Api.DTOs;
using WaiCoach.Api.Entities;
using WaiCoach.Api.Services;

namespace WaiCoach.Api.Tests;

/// <summary>
/// Verifies the meeting agenda travels from the service layer into the AI conversation call
/// (Admin UI -> API -> AI conversation context link in the end-to-end flow), and that omitting
/// it preserves the existing scenario-only behavior.
/// </summary>
public class PracticeSessionServiceAgendaTests
{
    [Fact]
    public async Task ReplyToUserAsync_ForwardsAgendaToConversationAiService()
    {
        using var db = CreateDb();
        var (scenario, user) = await SeedAsync(db);
        var ai = new FakeConversationAiService();
        var sut = new PracticeSessionService(db, ai, new FakeFeedbackAiServiceForAgenda(), NullLogger<PracticeSessionService>.Instance);
        var session = await SeedSessionAsync(db, scenario, user);

        await sut.ReplyToUserAsync(session, "Hello", CancellationToken.None, spokenTurn: true, agenda: "Discuss onboarding");

        Assert.Equal("Discuss onboarding", ai.LastAgenda);
        Assert.True(ai.LastSpokenTurn);
    }

    [Fact]
    public async Task ReplyToUserAsync_WithoutAgenda_PassesNullThrough()
    {
        using var db = CreateDb();
        var (scenario, user) = await SeedAsync(db);
        var ai = new FakeConversationAiService();
        var sut = new PracticeSessionService(db, ai, new FakeFeedbackAiServiceForAgenda(), NullLogger<PracticeSessionService>.Instance);
        var session = await SeedSessionAsync(db, scenario, user);

        await sut.ReplyToUserAsync(session, "Hello", CancellationToken.None);

        Assert.Null(ai.LastAgenda);
    }

    [Fact]
    public async Task CreateWithOpeningAsync_ForwardsAgendaForTextOpening()
    {
        using var db = CreateDb();
        var (scenario, user) = await SeedAsync(db);
        var ai = new FakeConversationAiService();
        var sut = new PracticeSessionService(db, ai, new FakeFeedbackAiServiceForAgenda(), NullLogger<PracticeSessionService>.Instance);

        await sut.CreateWithOpeningAsync(user.Id, scenario, CancellationToken.None, spokenTurn: false, agenda: "Discuss goals");

        Assert.Equal("Discuss goals", ai.LastAgenda);
    }

    [Fact]
    public async Task CreateWithOpeningAsync_SpokenTurn_SavesOpeningAndForwardsAgenda()
    {
        using var db = CreateDb();
        var (scenario, user) = await SeedAsync(db);
        var ai = new FakeConversationAiService();
        var sut = new PracticeSessionService(db, ai, new FakeFeedbackAiServiceForAgenda(), NullLogger<PracticeSessionService>.Instance);

        var session = await sut.CreateWithOpeningAsync(user.Id, scenario, CancellationToken.None, spokenTurn: true, agenda: "Discuss goals");

        Assert.Equal(1, ai.CallCount);
        Assert.True(ai.LastSpokenTurn);
        Assert.Equal("Discuss goals", ai.LastAgenda);
        var opening = Assert.Single(session.Messages.DistinctBy(m => m.Id));
        Assert.Equal("AI", opening.SenderType);
        Assert.Equal(ai.Reply, opening.Message);
    }

    private static WaiCoachDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<WaiCoachDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new WaiCoachDbContext(options);
    }

    private static async Task<(Scenario Scenario, User User)> SeedAsync(WaiCoachDbContext db)
    {
        var scenario = new Scenario
        {
            Id = Guid.NewGuid(),
            Role = "Project Manager",
            Name = "Kickoff",
            Objective = "Build trust",
            Difficulty = "Green",
            PersonaName = "John",
            PersonaRole = "VP",
            PersonaDescription = "Patient",
            SystemPrompt = "x",
            GoldenRules = "[]",
            Status = "Active"
        };
        var user = new User { Id = Guid.NewGuid(), Name = "Learner", Email = "learner@example.com", Role = "Project Manager" };
        db.Scenarios.Add(scenario);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return (scenario, user);
    }

    private static async Task<PracticeSession> SeedSessionAsync(WaiCoachDbContext db, Scenario scenario, User user)
    {
        var session = new PracticeSession
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            ScenarioId = scenario.Id,
            Scenario = scenario,
            StartedAt = DateTime.UtcNow,
            Status = "InProgress"
        };
        db.PracticeSessions.Add(session);
        await db.SaveChangesAsync();
        return session;
    }
}

internal sealed class FakeConversationAiService : IConversationAiService
{
    public string? LastAgenda { get; private set; }
    public bool LastSpokenTurn { get; private set; }
    public int CallCount { get; private set; }
    public string Reply { get; set; } = "Thanks for sharing.";

    public Task<string> GenerateCustomerReplyAsync(
        Scenario scenario,
        IReadOnlyList<ConversationMessage> history,
        CancellationToken cancellationToken = default,
        bool spokenTurn = false,
        string? agenda = null)
    {
        CallCount++;
        LastAgenda = agenda;
        LastSpokenTurn = spokenTurn;
        return Task.FromResult(Reply);
    }
}

internal sealed class FakeFeedbackAiServiceForAgenda : IFeedbackAiService
{
    public Task<ClaudeFeedbackResponse> EvaluateSessionAsync(
        Scenario scenario,
        IReadOnlyList<ConversationMessage> transcript,
        CancellationToken cancellationToken = default)
        => throw new NotImplementedException();
}
