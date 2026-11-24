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
    public void Plan_NoAiMessageYet_GreetsAndAsksForIntroduction()
    {
        var step = Plan(Items, Array.Empty<ConversationMessage>());

        Assert.Equal(InterviewStepKind.Greet, step.Kind);
        Assert.Equal(Items[0], step.NextQuestion);
    }

    [Fact]
    public void Plan_CandidateHasNotIntroduced_AsksForIntroductionAgain()
    {
        var history = Conversation(
            ("AI", "Hello, I am Ananya. Could you briefly introduce yourself?"),
            ("User", "Hello."));

        var step = Plan(Items, history);

        Assert.Equal(InterviewStepKind.Introduce, step.Kind);
    }

    [Fact]
    public void Plan_CandidateIntroduced_AsksTheFirstScriptedQuestion()
    {
        var history = Conversation(
            ("AI", "Hello, I am Ananya. Could you briefly introduce yourself?"),
            ("User", "My name is Asha and I have three years of ASP.NET Core experience."));

        var step = Plan(Items, history);

        Assert.Equal(InterviewStepKind.AskFirst, step.Kind);
        Assert.Equal(Items[0], step.NextQuestion);
    }

    [Fact]
    public void Plan_CandidateAsksToStart_SkipsIntroductionAndAsksFirstQuestion()
    {
        var history = Conversation(
            ("AI", "Hello, I am Ananya. Could you briefly introduce yourself?"),
            ("User", "Ask me the question."));

        var step = Plan(Items, history);

        Assert.Equal(InterviewStepKind.AskFirst, step.Kind);
    }

    [Fact]
    public void IsAcceptableReply_DuringIntroduction_RejectsScriptedQuestion()
    {
        var step = new InterviewStep(InterviewStepKind.Greet, null, -1, Items[0]);

        Assert.False(IsAcceptableReply(
            "What is a class, and what is an object?",
            step,
            Items,
            Array.Empty<ConversationMessage>()));
        Assert.True(IsAcceptableReply(
            "Hello, I am Ananya. Could you briefly introduce yourself?",
            step,
            Items,
            Array.Empty<ConversationMessage>()));
    }

    [Fact]
    public void FallbackReply_Greet_AsksForIntroduction()
    {
        var step = new InterviewStep(InterviewStepKind.Greet, null, -1, Items[0]);

        Assert.Contains("introduce yourself", FallbackReply(step));
        Assert.DoesNotContain(Items[0], FallbackReply(step));
    }

    [Fact]
    public void Plan_FirstRealAnswer_IsJudgedBeforeMovingOn()
    {
        var history = Conversation(
            ("AI", Items[0]),
            ("User", "A class is a blueprint and an object is a live instance created from that class."));

        var step = Plan(Items, history);

        Assert.Equal(InterviewStepKind.Judge, step.Kind);
        Assert.Equal(Items[0], step.CurrentQuestion);
        Assert.Equal(Items[1], step.NextQuestion);
    }

    [Fact]
    public void Plan_AfterProbeIsAnswered_MovesOnToTheNextQuestion()
    {
        var history = Conversation(
            ("AI", Items[0]),
            ("User", "A class is a blueprint and an object is a live instance created from that class."),
            ("AI", "Could you give one example of a class from your own project?"),
            ("User", "In my shop app, a Product class holds price and name, and each product is an object."));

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

        Assert.Equal(InterviewStepKind.Judge, step.Kind);
        Assert.Equal(Items[2], step.CurrentQuestion);
        Assert.Equal(Items[3], step.NextQuestion);
    }

    [Fact]
    public void IsAcceptableReply_JudgeStep_AllowsProbeOnCurrentOrNextQuestion()
    {
        var history = Conversation(("AI", Items[0]), ("User", "A class is a blueprint and an object is a live instance."));
        var step = new InterviewStep(InterviewStepKind.Judge, Items[0], 0, Items[1]);

        Assert.True(IsAcceptableReply("Good. Could you give one example from your own project?", step, Items, history));
        Assert.True(IsAcceptableReply("Thanks. What is encapsulation? Give one example from a login form.", step, Items, history));
    }

    [Fact]
    public void IsAcceptableReply_JudgeStep_RejectsTeachingTheAnswer()
    {
        var history = Conversation(("AI", Items[0]), ("User", "A class is a blueprint and an object is a live instance."));
        var step = new InterviewStep(InterviewStepKind.Judge, Items[0], 0, Items[1]);

        Assert.False(IsAcceptableReply(
            "Not quite. The correct answer is that a class is a template. Could you explain more?",
            step,
            Items,
            history));
    }

    [Fact]
    public void Plan_ParaphraseThatOmitsTheQuestionWord_IsStillJudged()
    {
        var history = Conversation(
            ("AI", Items[0]),
            ("User", "A class is a blueprint and an object is an instance of that class."),
            ("AI", Items[1]),
            ("User", "It means hiding the details and exposing only what a caller needs."));

        Assert.Equal(InterviewStepKind.Judge, Plan(Items, history).Kind);
    }

    [Fact]
    public void Plan_SecondUnrelatedReply_DoesNotAskAnotherQuestion()
    {
        var history = Conversation(
            ("AI", Items[0]),
            ("User", "A class is a blueprint and an object is an instance of that class."),
            ("AI", Items[1]),
            ("User", "Overriding means the implementation is different."),
            ("AI", Items[2]),
            ("User", "Encapsulation also hides the data from outside."));

        var step = Plan(Items, history);

        Assert.Equal(InterviewStepKind.Continue, step.Kind);
        Assert.Equal("Please go on.", FallbackReply(step));
    }

    [Fact]
    public void Plan_QuestionToTheCoach_IsAnsweredNotTreatedAsAnAnswerPiece()
    {
        var history = Conversation(
            ("AI", Items[1]),
            ("User", "So can I need to answer?"));

        var step = Plan(Items, history);

        Assert.Equal(InterviewStepKind.Clarify, step.Kind);
        Assert.Equal("Of course. " + Items[1], FallbackReply(step));
    }

    [Fact]
    public void Plan_AnswerAttemptEndingWithAQuestionMark_IsNotAClarification()
    {
        var history = Conversation(
            ("AI", Items[1]),
            ("User", "Whether it is?"));

        Assert.NotEqual(InterviewStepKind.Clarify, Plan(Items, history).Kind);
    }

    [Theory]
    [InlineData("Hello.")]
    [InlineData("Hello, can you hear me?")]
    [InlineData("Are you there?")]
    public void Plan_PresenceCheck_IsAnsweredBeforeAskingAgain(string text)
    {
        var history = Conversation(("AI", Items[1]), ("User", text));

        var step = Plan(Items, history);

        Assert.Equal(InterviewStepKind.Present, step.Kind);
        Assert.Equal("Yes, I can hear you. " + Items[1], FallbackReply(step));
    }

    [Fact]
    public void Plan_PresenceCheckAfterAnAnswer_DoesNotRepeatTheQuestion()
    {
        var history = Conversation(
            ("AI", Items[1]),
            ("User", "Encapsulation hides details and exposes only what is required."),
            ("User", "Hello, can you hear me?"));

        var step = Plan(Items, history);

        Assert.Equal(InterviewStepKind.Present, step.Kind);
        Assert.Equal("Yes, I can hear you. Please go ahead.", FallbackReply(step));
    }

    [Fact]
    public void Plan_CantHearYou_StillRepeatsTheQuestion()
    {
        var history = Conversation(("AI", Items[1]), ("User", "Sorry, I can't hear you. Can you repeat?"));

        Assert.Equal(InterviewStepKind.RepeatCurrent, Plan(Items, history).Kind);
    }

    [Fact]
    public void IsSilentStep_OnlyAnImmediateSecondWait_StaysQuiet()
    {
        var afterTakeYourTime = Conversation(("AI", Items[0]), ("User", "OK."), ("AI", "Take your time."), ("User", "So OK."));
        var firstWait = Conversation(("AI", Items[0]), ("User", "OK."));

        Assert.True(IsSilentStep(new InterviewStep(InterviewStepKind.Wait, Items[0], 0, Items[1]), afterTakeYourTime));
        Assert.False(IsSilentStep(new InterviewStep(InterviewStepKind.Wait, Items[0], 0, Items[1]), firstWait));
        Assert.False(IsSilentStep(new InterviewStep(InterviewStepKind.Continue, Items[0], 0, Items[1]), firstWait));
        Assert.False(IsSilentStep(new InterviewStep(InterviewStepKind.Judge, Items[0], 0, Items[1]), firstWait));
    }

    [Fact]
    public async Task GenerateReply_PresenceCheck_SpeaksAtOnceWithoutTheModel()
    {
        var capture = new CaptureHandler();
        var sut = CreateSut(capture);
        var history = Conversation(("AI", Items[1]), ("User", "Hello, can you hear me?"));

        var reply = await sut.GenerateCustomerReplyAsync(InterviewScenario(ScriptPrompt), history, spokenTurn: true);

        Assert.Equal("Yes, I can hear you. " + Items[1], reply);
        Assert.Equal(string.Empty, capture.Body);
    }

    [Fact]
    public async Task GenerateReply_SplitAnswerPiece_GetsAShortSpokenLineNeverSilence()
    {
        var capture = new CaptureHandler();
        var sut = CreateSut(capture);
        var history = Conversation(
            ("AI", Items[0]),
            ("User", "A class is a blueprint and an object is an instance of that class."),
            ("AI", Items[1]),
            ("User", "Overriding means the implementation is different."),
            ("AI", Items[2]),
            ("User", "Encapsulation also hides the data from outside."));

        var reply = await sut.GenerateCustomerReplyAsync(InterviewScenario(ScriptPrompt), history, spokenTurn: true);

        Assert.Equal("Please go on.", reply);
        Assert.Equal(string.Empty, capture.Body);
    }

    [Fact]
    public void ContinueReply_ChangesWording_SoTheCoachDoesNotRepeatItself()
    {
        var history = Conversation(("AI", "Please go on."), ("User", "and then the other part"));

        Assert.NotEqual("Please go on.", ContinueReply(history));
    }

    [Fact]
    public void FallbackReply_JudgeStep_MovesOnToTheNextQuestion()
    {
        var step = new InterviewStep(InterviewStepKind.Judge, Items[0], 0, Items[1]);

        Assert.Equal(Items[1], FallbackReply(step));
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
    public void Plan_ClosingLineAlreadySaid_LaterTurnGetsFarewellNotAnotherClose()
    {
        var history = InOrder(Items
            .SelectMany(item => Conversation(("AI", item), ("User", "A complete answer that covers the main idea clearly.")))
            .Concat(Conversation(
                ("AI", "Thank you, that's all the questions I have for today. Goodbye."),
                ("User", "Thanks, bye."))));

        Assert.Equal(InterviewStepKind.Farewell, Plan(Items, history).Kind);
    }

    [Fact]
    public void IsClosingDelivered_FalseMidInterview_TrueOnceClosingLineIsSaid()
    {
        var midway = Conversation(("AI", Items[0]), ("User", "A complete answer about classes and objects here."));
        Assert.False(IsClosingDelivered(Items, midway));

        var closed = InOrder(Items
            .SelectMany(item => Conversation(("AI", item), ("User", "A complete answer that covers the main idea clearly.")))
            .Concat(Conversation(("AI", "Thank you, that's all the questions I have for today. Goodbye."))));
        Assert.True(IsClosingDelivered(Items, closed));
    }

    [Fact]
    public void IsClosingLine_RecognisesClosingButNotAQuestion()
    {
        Assert.True(IsClosingLine("Thank you, that's all the questions I have for today."));
        Assert.True(IsClosingLine("Goodbye."));
        Assert.False(IsClosingLine("Could you tell me the difference between joins?"));
    }

    [Fact]
    public void FallbackReply_Farewell_IsAShortGoodbye()
    {
        var line = FallbackReply(new InterviewStep(InterviewStepKind.Farewell, null, -1, null));

        Assert.True(IsClosingLine(line));
        Assert.DoesNotContain("?", line);
    }

    [Fact]
    public void Plan_AllQuestionsAnswered_InvitesQuestionsBeforeGoodbye()
    {
        var history = InOrder(Items
            .SelectMany(item => Conversation(("AI", item), ("User", "A complete answer that covers the main idea clearly."))));

        var step = Plan(Items, history);
        var line = FallbackReply(step);

        Assert.Equal(InterviewStepKind.Close, step.Kind);
        Assert.Contains("?", line);
        Assert.False(IsClosingLine(line));
    }

    [Fact]
    public void Plan_CandidateRepliesToInvitation_GetsGoodbye()
    {
        var history = InOrder(Items
            .SelectMany(item => Conversation(("AI", item), ("User", "A complete answer that covers the main idea clearly.")))
            .Concat(Conversation(
                ("AI", "Thank you for your answers. Do you want to ask me anything?"),
                ("User", "No, thank you."))));

        Assert.Equal(InterviewStepKind.Farewell, Plan(Items, history).Kind);
    }

    [Fact]
    public void IsClosingDelivered_FalseWhileInvitingQuestions()
    {
        var history = InOrder(Items
            .SelectMany(item => Conversation(("AI", item), ("User", "A complete answer that covers the main idea clearly.")))
            .Concat(Conversation(("AI", "Thank you for your answers. Do you want to ask me anything?"))));

        Assert.False(IsClosingDelivered(Items, history));
    }

    [Fact]
    public void IsAcceptableReply_CloseMustInviteQuestions()
    {
        var step = new InterviewStep(InterviewStepKind.Close, null, -1, null);

        Assert.False(IsAcceptableReply("Thank you, goodbye.", step, Items, Array.Empty<ConversationMessage>()));
        Assert.True(IsAcceptableReply("Thank you for your answers. Do you want to ask me anything?", step, Items, Array.Empty<ConversationMessage>()));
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

        var reply = await sut.GenerateCustomerReplyAsync(scenario, history, spokenTurn: true);

        Assert.Equal("Thank you for your answers. Do you want to ask me anything?", reply);
        Assert.Equal(string.Empty, capture.Body);
    }

    private const string ExpectedPrompt =
        """
        1. What is a class, and what is an object?
           Expected: Q1POINTALPHA a class is a blueprint and an object is an instance of it.
        2. What is encapsulation? Give one example from a login form.
           Expected: Q2POINTBRAVO hiding internal state behind methods.
        3. What is the difference between an INNER JOIN and a LEFT JOIN?
        """;

    [Fact]
    public void ParseExpectedPoints_AlignsWithEachQuestion()
    {
        var points = ParseExpectedPoints(ExpectedPrompt);

        Assert.Equal(3, points.Count);
        Assert.StartsWith("Q1POINTALPHA", points[0]);
        Assert.StartsWith("Q2POINTBRAVO", points[1]);
        Assert.Null(points[2]);
        Assert.Equal(ParseQuestionList(ExpectedPrompt).Count, points.Count);
    }

    [Fact]
    public void StripExpectedPoints_RemovesOnlyTheExpectedLines()
    {
        var stripped = StripExpectedPoints(ExpectedPrompt)!;

        Assert.DoesNotContain("Q1POINTALPHA", stripped);
        Assert.DoesNotContain("Q2POINTBRAVO", stripped);
        Assert.Contains("1. What is a class, and what is an object?", stripped);
        Assert.Contains("3. What is the difference between an INNER JOIN and a LEFT JOIN?", stripped);
    }

    [Fact]
    public void BuildDirective_JudgeWithKeyPoints_KeepsThemPrivate()
    {
        var step = new InterviewStep(InterviewStepKind.Judge, Items[0], 0, Items[1]);

        var directive = BuildDirective(step, "a class is a blueprint");

        Assert.Contains("which are private", directive);
        Assert.Contains("a class is a blueprint", directive);
        Assert.Contains("Never read the key points out", directive);
        Assert.Contains(Items[1], directive);
    }

    [Fact]
    public void BuildDirective_JudgeWithoutKeyPoints_UsesGeneralJudgement()
    {
        var step = new InterviewStep(InterviewStepKind.Judge, Items[0], 0, Items[1]);

        var directive = BuildDirective(step, null);

        Assert.DoesNotContain("which are private", directive);
        Assert.Contains("correct and reasonably complete", directive);
        Assert.Contains("A long answer is not automatically correct", directive);
        Assert.Contains("off topic", directive);
        Assert.Contains("do not say thanks", directive);
    }

    [Fact]
    public async Task GenerateReply_KeyPointsAreNotInGeneralGuidance()
    {
        var capture = new CaptureHandler();
        var sut = CreateSut(capture);

        await sut.GenerateCustomerReplyAsync(InterviewScenario(ExpectedPrompt), Array.Empty<ConversationMessage>(), spokenTurn: true);

        Assert.DoesNotContain("Q1POINTALPHA", capture.Body);
        Assert.DoesNotContain("Q2POINTBRAVO", capture.Body);
    }

    [Fact]
    public async Task GenerateReply_JudgedQuestionGetsOnlyItsOwnKeyPoints()
    {
        var capture = new CaptureHandler();
        var sut = CreateSut(capture);
        var history = Conversation(
            ("AI", Items[0]),
            ("User", "A class is a blueprint and an object is a live instance created from that class."));

        await sut.GenerateCustomerReplyAsync(InterviewScenario(ExpectedPrompt), history, spokenTurn: true);

        Assert.Contains("Q1POINTALPHA", capture.Body);
        Assert.DoesNotContain("Q2POINTBRAVO", capture.Body);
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

    /// <summary>Gives a combined history strictly increasing timestamps, so several Conversation() calls keep their order.</summary>
    private static List<ConversationMessage> InOrder(IEnumerable<ConversationMessage> messages)
    {
        var start = DateTime.UtcNow.AddHours(-1);
        return messages.Select((m, i) => new ConversationMessage
        {
            Id = m.Id,
            SenderType = m.SenderType,
            Message = m.Message,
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
