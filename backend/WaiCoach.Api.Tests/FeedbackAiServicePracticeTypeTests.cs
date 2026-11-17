using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using WaiCoach.Api.Entities;
using WaiCoach.Api.Options;
using WaiCoach.Api.Services;

namespace WaiCoach.Api.Tests;

public class FeedbackAiServicePracticeTypeTests
{
    [Fact]
    public async Task RolePlay_KeepsTheCustomerEvaluationPrompt()
    {
        var capture = new FeedbackCaptureHandler();
        var sut = CreateSut(capture);

        await sut.EvaluateSessionAsync(SampleScenario(practiceType: "RolePlay"), Transcript());

        Assert.Contains("customer persona", capture.Body);
        Assert.Contains("Project Manager employee", capture.Body);
        Assert.Contains("Golden Rules:", capture.Body);
        Assert.DoesNotContain("interview practice", capture.Body);
    }

    [Fact]
    public async Task BlankPracticeType_StaysOnTheCustomerEvaluationPrompt()
    {
        var capture = new FeedbackCaptureHandler();
        var sut = CreateSut(capture);

        await sut.EvaluateSessionAsync(SampleScenario(practiceType: ""), Transcript());

        Assert.Contains("customer persona", capture.Body);
        Assert.Contains("Golden Rules:", capture.Body);
        Assert.DoesNotContain("interview practice", capture.Body);
    }

    [Fact]
    public async Task Interview_EvaluatesTheCandidate_AndKeepsTheSameScoreShape()
    {
        var capture = new FeedbackCaptureHandler();
        var sut = CreateSut(capture);

        var result = await sut.EvaluateSessionAsync(SampleScenario(practiceType: "Interview"), Transcript());

        Assert.Contains("interview practice conversation", capture.Body);
        Assert.Contains("Interviewer:", capture.Body);
        Assert.Contains("customerSentiment", capture.Body);
        Assert.DoesNotContain("customer persona", capture.Body);
        Assert.DoesNotContain("Project Manager employee", capture.Body);
        Assert.Equal(7, result.OverallScore);
        Assert.Equal("Positive", result.CustomerSentiment);
    }

    private static FeedbackAiService CreateSut(FeedbackCaptureHandler handler)
    {
        return new FeedbackAiService(
            new HttpClient(handler),
            MsOptions.Create(new OpenRouterOptions
            {
                ApiKey = "test-openrouter",
                Model = "openrouter/free",
                BaseUrl = "https://openrouter.ai/api/v1",
                MaxTokens = 256
            }),
            MsOptions.Create(new AzureOpenAIOptions()),
            NullLogger<FeedbackAiService>.Instance);
    }

    private static Scenario SampleScenario(string practiceType) => new()
    {
        Id = Guid.NewGuid(),
        Name = "Backend interview",
        Objective = "Explain a past project",
        Difficulty = "Yellow",
        PersonaName = "Priya Sharma",
        PersonaRole = "Engineering Manager",
        GoldenRules = "[\"Answers with a clear result\"]",
        PracticeType = practiceType
    };

    private static List<ConversationMessage> Transcript() =>
    [
        new()
        {
            Id = Guid.NewGuid(),
            SenderType = "User",
            Message = "I led the API migration.",
            CreatedAt = DateTime.UtcNow
        }
    ];

    [Fact]
    public async Task Interview_ReturnsOneReviewPerQuestion_WithTextFromTheTranscript()
    {
        const string modelOutput = """{"overallScore":9,"customerSentiment":"Neutral","strengths":[],"improvements":[],"goldenRules":[{"rule":"Answers with a clear result","result":"Met","comment":"Good"}],"questionJudgements":[{"index":1,"verdict":"Correct","reason":"Clear definition.","betterAnswer":"Ignored when correct."},{"index":2,"verdict":"Incorrect","reason":"Mixed up the two.","betterAnswer":"A class is a blueprint; an object is an instance."}]}""";
        var capture = new FeedbackCaptureHandler(modelOutput);
        var sut = CreateSut(capture);
        var transcript = new List<ConversationMessage>
        {
            Message("AI", "What is a class, and what is an object?", 0),
            Message("User", "A class is a blueprint and an object is an instance.", 1),
            Message("AI", "What is polymorphism?", 2),
            Message("User", "Many forms of one method.", 3)
        };

        var result = await sut.EvaluateSessionAsync(SampleScenario(practiceType: "Interview"), transcript);

        Assert.Equal(2, result.QuestionReviews.Count);
        Assert.Equal("What is a class, and what is an object?", result.QuestionReviews[0].Question);
        Assert.Equal("A class is a blueprint and an object is an instance.", result.QuestionReviews[0].LearnerAnswer);
        Assert.Equal("Correct", result.QuestionReviews[0].Verdict);
        Assert.Equal(string.Empty, result.QuestionReviews[0].BetterAnswer);
        Assert.Equal("Incorrect", result.QuestionReviews[1].Verdict);
        Assert.Equal("A class is a blueprint; an object is an instance.", result.QuestionReviews[1].BetterAnswer);
        Assert.Equal(5, result.OverallScore);
        Assert.Equal("Answers the questions", result.GoldenRules[0].Rule);
        Assert.Equal("Answers clearly", result.GoldenRules[1].Rule);
        Assert.DoesNotContain(result.GoldenRules, rule => rule.Rule == "Answers with a clear result");
        Assert.Contains("Q1. Question: What is a class, and what is an object?", capture.Body);
        Assert.Contains("Q2. Question: What is polymorphism?", capture.Body);
        Assert.DoesNotContain("Golden Rules:", capture.Body);
    }

    [Fact]
    public async Task RolePlay_HasNoQuestionReviews_EvenIfTheModelReturnsSome()
    {
        const string modelOutput = """{"overallScore":6,"customerSentiment":"Positive","strengths":[],"improvements":[],"goldenRules":[],"questionJudgements":[{"index":1,"verdict":"Correct","reason":"Fine.","betterAnswer":""}]}""";
        var capture = new FeedbackCaptureHandler(modelOutput);
        var sut = CreateSut(capture);

        var result = await sut.EvaluateSessionAsync(SampleScenario(practiceType: "RolePlay"), Transcript());

        Assert.Empty(result.QuestionReviews);
        Assert.Equal(6, result.OverallScore);
        Assert.DoesNotContain("Q1. Question:", capture.Body);
    }

    private static ConversationMessage Message(string senderType, string text, int secondsOffset) => new()
    {
        Id = Guid.NewGuid(),
        SenderType = senderType,
        Message = text,
        CreatedAt = new DateTime(2026, 11, 9, 8, 0, 0, DateTimeKind.Utc).AddSeconds(secondsOffset)
    };

    private sealed class FeedbackCaptureHandler : HttpMessageHandler
    {
        private readonly string _modelOutput;

        public FeedbackCaptureHandler(string? modelOutput = null)
        {
            _modelOutput = modelOutput
                ?? """{"overallScore":7,"customerSentiment":"Positive","strengths":["Clear"],"improvements":[],"goldenRules":[{"rule":"Answers with a clear result","result":"Met","comment":"Good"}]}""";
        }

        public string Body { get; private set; } = string.Empty;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            var json = JsonSerializer.Serialize(new
            {
                choices = new[]
                {
                    new
                    {
                        message = new
                        {
                            content = _modelOutput
                        }
                    }
                }
            });
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        }
    }
}
