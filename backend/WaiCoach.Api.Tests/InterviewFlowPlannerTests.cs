using Microsoft.Extensions.Logging.Abstractions;
using WaiCoach.Api.Entities;
using WaiCoach.Api.Options;
using WaiCoach.Api.Services;
using static WaiCoach.Api.Services.InterviewFlowPlanner;

namespace WaiCoach.Api.Tests;

/// <summary>
/// Interview scripts are followed in code: the next question is chosen from the scenario's numbered
/// list, paraphrases of asked questions count as asked, and a reply that repeats or says "move on"
/// is replaced by a scripted line.
/// </summary>
public class InterviewFlowPlannerTests
{
    private const string ScriptPrompt =
        """
        Ask one question from this list, wait for the answer, then ask the next.

        1. What is a class, and what is an object?
        2. What is encapsulation? Give one example from a login form.
        3. What is the difference between an INNER JOIN and a LEFT JOIN?
        4. What is an index, and when can it make a query slower?
        Do not teach the answer.
        """;

    private static readonly List<string> Items = ParseQuestionList(ScriptPrompt);

    [Fact]
    public void ParseQuestionList_ReadsNumberedItemsInOrder()
    {
        Assert.Equal(4, Items.Count);
        Assert.Equal("What is a class, and what is an object?", Items[0]);
        Assert.Equal("What is an index, and when can it make a query slower?", Items[3]);
    }

    [Fact]
    public void ParseQuestionList_NoNumberedLines_ReturnsEmpty()
    {
        Assert.Empty(ParseQuestionList("Ask open questions. Be friendly."));
        Assert.Empty(ParseQuestionList(null));
    }

    [Fact]
    public void Plan_NoAiMessageYet_AsksTheFirstQuestion()
    {
        var step = Plan(Items, Array.Empty<ConversationMessage>());

        Assert.Equal(InterviewStepKind.AskFirst, step.Kind);
        Assert.Equal(Items[0], step.NextQuestion);
    }

    [Fact]
    public void Plan_AfterSubstantiveAnswer_AsksTheNextQuestion()
    {
        var history = Conversation(
            ("AI", Items[0]),
            ("User", "A class is a blueprint and an object is a live instance created from that class."));

        var step = Plan(Items, history);

        Assert.Equal(InterviewStepKind.AskNext, step.Kind);
        Assert.Equal(Items[1], step.NextQuestion);
    }

    [Fact]
    public void Plan_ParaphrasedQuestionAlreadyAsked_IsNotAskedAgain()
    {
        var history = Conversation(
            ("AI", Items[0]),
            ("User", "A class is a blueprint and an object is a live instance created from that class."),
            ("AI", Items[1]),
            ("User", "Encapsulation hides the internal state and exposes only the methods a caller needs."),
            ("AI", "Could you tell me the difference between INNER JOIN and LEFT JOIN?"),
            ("User", "An inner join returns only matching rows while a left join keeps every row from the first table."));

        var step = Plan(Items, history);

        Assert.Equal(InterviewStepKind.AskNext, step.Kind);
        Assert.Equal(Items[3], step.NextQuestion);
    }

    [Fact]
    public void Plan_AcknowledgementRightAfterQuestion_WaitsForAnAnswer()
    {
        var history = Conversation(("AI", Items[0]), ("User", "OK."));

        var step = Plan(Items, history);

        Assert.Equal(InterviewStepKind.Wait, step.Kind);
    }

    [Fact]
    public void Plan_RepeatRequest_RepeatsTheCurrentQuestionOnly()
    {
        var history = Conversation(("AI", Items[0]), ("User", "Sorry, can you repeat that?"));

        var step = Plan(Items, history);

        Assert.Equal(InterviewStepKind.RepeatCurrent, step.Kind);
        Assert.Equal(Items[0], step.CurrentQuestion);
    }

    [Fact]
    public void Plan_CandidateAsksToMoveOn_AsksTheNextQuestionDirectly()
    {
        var history = Conversation(("AI", Items[0]), ("User", "Yes, let's move on. Just ask me the question."));

        var step = Plan(Items, history);

        Assert.Equal(InterviewStepKind.AskNext, step.Kind);
        Assert.Equal(Items[1], step.NextQuestion);
    }

    [Fact]
    public void Plan_ShortAnswer_GetsOneFollowUpThenMovesOn()
    {
        var first = Conversation(("AI", Items[0]), ("User", "I am not sure."));
        Assert.Equal(InterviewStepKind.FollowUp, Plan(Items, first).Kind);

        var second = first.Concat(Conversation(
            ("AI", "Could you give one example?"),
            ("User", "I am still not sure."))).ToList();
        var step = Plan(Items, second);

        Assert.Equal(InterviewStepKind.AskNext, step.Kind);
        Assert.Equal(Items[1], step.NextQuestion);
    }

    [Fact]
    public void Plan_AllScriptedQuestionsAsked_Closes()
    {
        var history = Items
            .SelectMany(item => Conversation(("AI", item), ("User", "A complete answer that covers the main idea clearly.")))
            .ToList();

        Assert.Equal(InterviewStepKind.Close, Plan(Items, history).Kind);
    }

    [Fact]
    public void IsAcceptableReply_RejectsStockMoveOnPhrase()
    {
        var step = new InterviewStep(InterviewStepKind.AskNext, null, -1, Items[1]);

        Assert.False(IsAcceptableReply("Let's move on to the next new question.", step, Items, Array.Empty<ConversationMessage>()));
    }

    [Fact]
    public void IsAcceptableReply_RejectsReturningToAnAskedQuestion()
    {
        var history = Conversation(("AI", Items[2]), ("User", "A full answer about joins and matching rows here."));
        var step = new InterviewStep(InterviewStepKind.AskNext, null, -1, Items[3]);

        Assert.False(IsAcceptableReply(
            "Could you tell me the difference between INNER JOIN and LEFT JOIN?",
            step,
            Items,
            history));
        Assert.True(IsAcceptableReply(
            "Thanks. What is an index, and when can it make a query slower?",
            step,
            Items,
            history));
    }

    [Fact]
    public void IsAcceptableReply_RequiresAQuestionWhenAskingNext()
    {
        var step = new InterviewStep(InterviewStepKind.AskNext, null, -1, Items[1]);

        Assert.False(IsAcceptableReply("Thanks, that is clear.", step, Items, Array.Empty<ConversationMessage>()));
    }

    [Fact]
    public void FallbackReply_NeverUsesTheStockPhrase()
    {
        var step = new InterviewStep(InterviewStepKind.AskNext, null, -1, Items[1]);

        var reply = FallbackReply(step);

        Assert.Equal(Items[1], reply);
        Assert.DoesNotContain("move on", reply, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ReplyRepeatsAskedQuestion_CatchesParaphraseOfEarlierQuestion()
    {
        var history = Conversation(("AI", "What is the difference between an INNER JOIN and a LEFT JOIN?"));

        Assert.True(ConversationAiService.ReplyRepeatsAskedQuestion(
            "Could you tell me the difference between INNER JOIN and LEFT JOIN?",
            history));
        Assert.False(ConversationAiService.ReplyRepeatsAskedQuestion(
            "What is an index?",
            history));
    }

    [Fact]
    public void FirstSpokenInterviewLine_KeepsReactionBeforeTheQuestion()
    {
        Assert.Equal(
            "Thanks. What is an index, and when can it slow a query?",
            ConversationAiService.FirstSpokenInterviewLine("Thanks. What is an index, and when can it slow a query? Take your time."));
        Assert.Equal(
            "Thanks.",
            ConversationAiService.FirstSpokenInterviewLine("Thanks. That is clear."));
    }

    [Fact]
    public async Task GenerateReply_UsesScriptedNextQuestion_AndDropsStockReply()
    {
        var capture = new CaptureHandler();
        var sut = CreateSut(capture);
        var scenario = InterviewScenario(ScriptPrompt);
        var history = Conversation(
            ("AI", Items[0]),
            ("User", "A class is a blueprint and an object is a live instance created from that class."));

        var reply = await sut.GenerateCustomerReplyAsync(scenario, history, spokenTurn: true);

        Assert.Contains("Your next step", capture.Body);
        Assert.Contains(Items[1], capture.Body);
        Assert.Equal(Items[1], reply);
    }

    [Fact]
    public async Task GenerateReply_AllAsked_InvitesQuestionsWithoutRepeatingTheList()
    {
        var capture = new CaptureHandler();
        var sut = CreateSut(capture);
        var scenario = InterviewScenario(ScriptPrompt);
        var history = Items
            .SelectMany(item => Conversation(("AI", item), ("User", "A complete answer that covers the main idea clearly.")))
            .ToList();

        await sut.GenerateCustomerReplyAsync(scenario, history, spokenTurn: true);

        Assert.Contains("all scripted questions have been asked", capture.Body);
    }

    private static List<ConversationMessage> Conversation(params (string Sender, string Text)[] turns)
    {
        var start = DateTime.UtcNow.AddMinutes(-turns.Length);
        return turns.Select((turn, i) => new ConversationMessage
        {
            Id = Guid.NewGuid(),
            SenderType = turn.Sender,
            Message = turn.Text,
            CreatedAt = start.AddSeconds(i)
        }).ToList();
    }

    private static Scenario InterviewScenario(string systemPrompt) => new()
    {
        Id = Guid.NewGuid(),
        Name = "Full Stack Developer — Technical Interview",
        Objective = "Ask basic interview questions.",
        Difficulty = "Green",
        PersonaName = "Ananya",
        PersonaRole = "Interviewer",
        PersonaDescription = "Professional",
        PracticeType = ScenarioPracticeTypes.Interview,
        SystemPrompt = systemPrompt
    };

    private static ConversationAiService CreateSut(CaptureHandler handler)
    {
        return new ConversationAiService(
            new HttpClient(handler),
            MsOptions.Create(new OpenRouterOptions
            {
                ApiKey = "test-openrouter",
                Model = "openrouter/free",
                BaseUrl = "https://openrouter.ai/api/v1",
                MaxTokens = 256
            }),
            MsOptions.Create(new AzureOpenAIOptions()),
            MsOptions.Create(new RagOptions { Enabled = false }),
            new FakeKnowledgeRetrievalService(),
            NullLogger<ConversationAiService>.Instance);
    }
}
