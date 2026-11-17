using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using WaiCoach.Api.DTOs;
using WaiCoach.Api.Entities;
using WaiCoach.Api.Options;

namespace WaiCoach.Api.Services;

/// <summary>
/// Calls OpenRouter with a separate evaluation prompt to score a completed practice session.
/// Does not participate in the live customer conversation.
/// </summary>
public class FeedbackAiService : IFeedbackAiService
{
    private readonly HttpClient _httpClient;
    private readonly OpenRouterOptions _options;
    private readonly AzureOpenAIOptions _azureOpenAI;
    private readonly ILogger<FeedbackAiService> _logger;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private const string FeedbackSystemPrompt =
        """
        You are an evaluator for a professional communication role-play coaching application.
        You are NOT the customer.
        Analyze the transcript and return ONLY valid JSON.
        Do not include markdown fences or commentary outside JSON.
        """;

    private const string InterviewFeedbackSystemPrompt =
        """
        You are an evaluator for an interview practice session.
        You are NOT the interviewer.
        Analyze the transcript and return ONLY valid JSON.
        Do not include markdown fences or commentary outside JSON.
        """;

    public FeedbackAiService(
        HttpClient httpClient,
        IOptions<OpenRouterOptions> options,
        IOptions<AzureOpenAIOptions> azureOpenAI,
        ILogger<FeedbackAiService> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _azureOpenAI = azureOpenAI.Value;
        _logger = logger;
    }

    public async Task<ClaudeFeedbackResponse> EvaluateSessionAsync(
        Scenario scenario,
        IReadOnlyList<ConversationMessage> transcript,
        CancellationToken cancellationToken = default)
    {
        LlmRequestFactory.EnsureConfigured(_azureOpenAI, _options);

        var isInterview = ScenarioPracticeTypes.IsInterview(scenario.PracticeType);
        var questionTurns = isInterview
            ? InterviewQuestionReview.BuildQuestionTurns(transcript)
            : new List<InterviewQuestionReview.QuestionTurn>();

        var evaluationUserPrompt = BuildEvaluationUserPrompt(scenario, transcript, questionTurns);

        // Interview feedback returns one verdict per question, so it needs more output room.
        var maxTokens = isInterview
            ? Math.Max(LlmRequestFactory.MaxTokens(_azureOpenAI, _options), 3000)
            : Math.Max(LlmRequestFactory.MaxTokens(_azureOpenAI, _options), 1500);

        var payload = LlmRequestFactory.CreateChatPayload(
            _azureOpenAI,
            _options,
            new[]
            {
                new
                {
                    role = "system",
                    content = (isInterview
                        ? InterviewFeedbackSystemPrompt
                        : FeedbackSystemPrompt).Trim()
                },
                new { role = "user", content = evaluationUserPrompt }
            },
            maxTokens);

        try
        {
            using var request = LlmRequestFactory.Create(payload, _azureOpenAI, _options);
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError(
                    "OpenRouter feedback API failed. Status={StatusCode} Body={Body}",
                    (int)response.StatusCode,
                    Truncate(body));

                throw new ClaudeApiException(
                    $"OpenRouter feedback request failed with status {(int)response.StatusCode}.",
                    (int)response.StatusCode);
            }

            LogTokenUsage(body, isInterview);

            var text = ExtractAssistantText(body);
            if (string.IsNullOrWhiteSpace(text))
            {
                throw new ClaudeApiException("OpenRouter returned an empty feedback response.");
            }

            var json = ExtractJson(text);
            var result = JsonSerializer.Deserialize<ClaudeFeedbackResponse>(json, JsonOptions)
                         ?? throw new ClaudeApiException("Unable to parse OpenRouter feedback JSON.");

            Normalize(result);
            result.QuestionReviews = isInterview
                ? InterviewQuestionReview.Merge(questionTurns, result.QuestionJudgements)
                : new List<QuestionReviewDto>();
            if (isInterview && result.QuestionReviews.Count > 0)
            {
                // The model still writes strengths and each verdict. The score and the criteria
                // come from those verdicts, so scenario Golden Rules cannot change an interview score.
                var score = InterviewQuestionReview.ScoreFromVerdicts(result.QuestionReviews);
                if (score is int calculated)
                {
                    result.OverallScore = calculated;
                }

                result.GoldenRules = InterviewQuestionReview.InterviewCriteria(result.QuestionReviews);
            }

            return result;
        }
        catch (ClaudeApiException)
        {
            throw;
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "OpenRouter feedback request timed out.");
            throw new ClaudeApiException("OpenRouter feedback request timed out.", (int)HttpStatusCode.GatewayTimeout, ex);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "OpenRouter feedback HTTP request failed.");
            throw new ClaudeApiException("Unable to reach OpenRouter API for feedback.", null, ex);
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Failed to parse OpenRouter feedback response.");
            throw new ClaudeApiException("OpenRouter feedback response was not valid JSON.", null, ex);
        }
    }

    private static string BuildEvaluationUserPrompt(
        Scenario scenario,
        IReadOnlyList<ConversationMessage> transcript,
        IReadOnlyList<InterviewQuestionReview.QuestionTurn> questionTurns)
    {
        var goldenRules = JsonSerializer.Deserialize<List<string>>(scenario.GoldenRules) ?? new List<string>();
        var goldenRulesText = string.Join(
            Environment.NewLine,
            goldenRules.Select((r, i) => $"{i + 1}. {r}"));

        var transcriptText = string.Join(
            Environment.NewLine,
            transcript
                .OrderBy(m => m.CreatedAt)
                .Select(m => $"{m.SenderType}: {m.Message}"));

        if (ScenarioPracticeTypes.IsInterview(scenario.PracticeType) && questionTurns.Count > 0)
        {
            return BuildInterviewQuestionPrompt(scenario, questionTurns);
        }

        if (ScenarioPracticeTypes.IsInterview(scenario.PracticeType))
        {
            return
                "Evaluate the candidate's answers in this interview practice conversation.\n\n" +
                $"Scenario: {scenario.Name}\n" +
                $"Objective: {scenario.Objective}\n" +
                $"Difficulty: {scenario.Difficulty}\n" +
                $"Interviewer: {scenario.PersonaName}, {scenario.PersonaRole}\n" +
                "Golden Rules:\n" +
                $"{goldenRulesText}\n\n" +
                "Transcript:\n" +
                $"{transcriptText}\n\n" +
                "Return ONLY valid JSON with this exact shape:\n" +
                "{\n" +
                "  \"overallScore\": 0,\n" +
                "  \"customerSentiment\": \"Positive\",\n" +
                "  \"strengths\": [],\n" +
                "  \"improvements\": [],\n" +
                "  \"goldenRules\": [\n" +
                "    {\n" +
                "      \"rule\": \"\",\n" +
                "      \"result\": \"Met\",\n" +
                "      \"comment\": \"\"\n" +
                "    }\n" +
                "  ]\n" +
                "}\n\n" +
                "Rules:\n" +
                "- overallScore must be an integer from 0 to 10.\n" +
                "- customerSentiment is the interviewer's overall impression and must be one of: Positive, Neutral, Negative.\n" +
                "- strengths and improvements must be arrays of short strings.\n" +
                "- goldenRules must include one object for each Golden Rule.\n" +
                "- result must be one of: Met, Partially Met, Not Met.";
        }

        return
            "Evaluate the Project Manager employee's performance in this conversation with the customer persona.\n\n" +
            $"Scenario: {scenario.Name}\n" +
            $"Objective: {scenario.Objective}\n" +
            $"Difficulty: {scenario.Difficulty}\n" +
            $"Customer persona: {scenario.PersonaName}, {scenario.PersonaRole}\n" +
            "Golden Rules:\n" +
            $"{goldenRulesText}\n\n" +
            "Transcript:\n" +
            $"{transcriptText}\n\n" +
            "Return ONLY valid JSON with this exact shape:\n" +
            "{\n" +
            "  \"overallScore\": 0,\n" +
            "  \"customerSentiment\": \"Positive\",\n" +
            "  \"strengths\": [],\n" +
            "  \"improvements\": [],\n" +
            "  \"goldenRules\": [\n" +
            "    {\n" +
            "      \"rule\": \"\",\n" +
            "      \"result\": \"Met\",\n" +
            "      \"comment\": \"\"\n" +
            "    }\n" +
            "  ]\n" +
            "}\n\n" +
            "Rules:\n" +
            "- overallScore must be an integer from 0 to 10.\n" +
            "- customerSentiment must be one of: Positive, Neutral, Negative.\n" +
            "- strengths and improvements must be arrays of short strings.\n" +
            "- goldenRules must include one object for each Golden Rule.\n" +
            "- result must be one of: Met, Partially Met, Not Met.";
    }

    private static string BuildInterviewQuestionPrompt(
        Scenario scenario,
        IReadOnlyList<InterviewQuestionReview.QuestionTurn> questionTurns)
    {
        var questionsText = string.Join(
            Environment.NewLine + Environment.NewLine,
            questionTurns.Select(turn =>
                $"Q{turn.Index}. Question: {turn.Question}\n" +
                $"    Candidate answer: {(turn.LearnerAnswer.Length == 0 ? "(no answer)" : turn.LearnerAnswer)}"));

        return
            "Grade each of the candidate's answers in this interview practice conversation.\n" +
            "Each question below was asked once. Repeated questions have already been merged.\n\n" +
            $"Scenario: {scenario.Name}\n" +
            $"Objective: {scenario.Objective}\n" +
            $"Difficulty: {scenario.Difficulty}\n" +
            $"Interviewer: {scenario.PersonaName}, {scenario.PersonaRole}\n\n" +
            "Questions and answers:\n" +
            $"{questionsText}\n\n" +
            "Return ONLY valid JSON with this exact shape:\n" +
            "{\n" +
            "  \"customerSentiment\": \"Positive\",\n" +
            "  \"strengths\": [],\n" +
            "  \"improvements\": [],\n" +
            "  \"questionJudgements\": [\n" +
            "    {\n" +
            "      \"index\": 1,\n" +
            "      \"verdict\": \"Correct\",\n" +
            "      \"reason\": \"\",\n" +
            "      \"betterAnswer\": \"\"\n" +
            "    }\n" +
            "  ]\n" +
            "}\n\n" +
            "Rules:\n" +
            "- Do not return an overall score or Golden Rules. The score is calculated from the verdicts.\n" +
            "- customerSentiment is the interviewer's overall impression and must be one of: Positive, Neutral, Negative.\n" +
            "- strengths and improvements must be arrays of short strings.\n" +
            "- questionJudgements must include exactly one object for each numbered question, using its number as index.\n" +
            "- verdict must be one of: Correct, Partly correct, Incorrect, Unclear, Not answered.\n" +
            "- Use Unclear when the answer is garbled, cut off, or does not make sense as speech. Do not mark it Incorrect.\n" +
            "- Use Not answered only when the candidate gave no answer to that question.\n" +
            "- Judge correctness with general technical knowledge expected of a professional software engineer.\n" +
            "- reason: one sentence, at most 25 words, saying what was right or what was missing.\n" +
            "- betterAnswer: the key points a strong answer would include, at most 30 words. Leave it empty when the verdict is Correct.";
    }

    private static void Normalize(ClaudeFeedbackResponse result)
    {
        result.OverallScore = Math.Clamp(result.OverallScore, 0, 10);
        result.Strengths ??= new List<string>();
        result.Improvements ??= new List<string>();
        result.GoldenRules ??= new List<GoldenRuleResultDto>();
        result.QuestionJudgements ??= new List<QuestionJudgementResponse>();

        if (string.IsNullOrWhiteSpace(result.CustomerSentiment))
        {
            result.CustomerSentiment = "Neutral";
        }
    }

    /// <summary>
    /// Logs the token counts for one feedback request. Interview feedback is marked separately so
    /// the per-question grading cost can be compared with role-play feedback.
    /// </summary>
    private void LogTokenUsage(string body, bool interview)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (!document.RootElement.TryGetProperty("usage", out var usage))
            {
                return;
            }

            var prompt = usage.TryGetProperty("prompt_tokens", out var promptTokens) ? promptTokens.GetInt32() : 0;
            var completion = usage.TryGetProperty("completion_tokens", out var completionTokens)
                ? completionTokens.GetInt32()
                : 0;
            _logger.LogInformation(
                "Feedback LLM tokens interview={Interview} prompt={PromptTokens} completion={CompletionTokens}",
                interview,
                prompt,
                completion);
        }
        catch (JsonException)
        {
            // Usage is optional. Feedback without it is still valid.
        }
    }

    private static string? ExtractAssistantText(string body)
    {
        using var document = JsonDocument.Parse(body);
        return document.RootElement
            .GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString();
    }

    private static string ExtractJson(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewLine = trimmed.IndexOf('\n');
            var lastFence = trimmed.LastIndexOf("```", StringComparison.Ordinal);
            if (firstNewLine >= 0 && lastFence > firstNewLine)
            {
                trimmed = trimmed[(firstNewLine + 1)..lastFence].Trim();
            }
        }

        var start = trimmed.IndexOf('{');
        var end = trimmed.LastIndexOf('}');
        if (start >= 0 && end > start)
        {
            return trimmed[start..(end + 1)];
        }

        return trimmed;
    }

    private static string Truncate(string value, int maxLength = 500)
        => string.IsNullOrEmpty(value) || value.Length <= maxLength
            ? value
            : value[..maxLength] + "...";
}
