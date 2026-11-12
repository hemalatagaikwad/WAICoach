using System.Text.RegularExpressions;
using WaiCoach.Api.Entities;

namespace WaiCoach.Api.Services;

/// <summary>
/// Keeps an interview on its scripted question list. The code decides which question comes next,
/// so the model cannot loop back to earlier questions, skip ahead, or run out of questions and say
/// "move on". The model only phrases the step it is given, and its reply is checked before it is spoken.
/// Only used for interview scenarios whose system prompt has a numbered question list.
/// </summary>
internal static class InterviewFlowPlanner
{
    internal const int MaxQuestions = 40;

    private const double MatchThreshold = 0.5;

    private static readonly Regex NumberedQuestionLine = new(
        @"^\s*\d{1,2}[.)]\s+(.+?)\s*$",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private static readonly Regex AdvancePattern = new(
        @"\b(move on|next question|next one|ask me|ask the question|ask something|please ask|start|ready|continue)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex RepeatPattern = new(
        @"\b(repeat|say that again|say again|hear me|can you hear|can't hear|cannot hear|couldn't hear|could not hear|didn't hear|did not hear)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex StockPhrasePattern = new(
        @"\b(move on|next new question|next question)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "a", "an", "the", "is", "are", "was", "were", "be", "been", "being", "what", "when", "which", "who",
        "how", "does", "do", "did", "can", "could", "would", "should", "will", "you", "your", "me", "my", "i",
        "we", "our", "of", "in", "on", "at", "to", "for", "and", "or", "that", "this", "it", "its", "with",
        "from", "by", "as", "so", "if", "then", "than", "one", "some", "give", "tell", "example", "between",
        "there", "here", "about", "just", "please", "also", "any", "let", "s", "sure", "have", "has", "had",
    };

    internal enum InterviewStepKind
    {
        AskFirst,
        AskNext,
        FollowUp,
        RepeatCurrent,
        Wait,
        Close,
    }

    internal sealed record InterviewStep(
        InterviewStepKind Kind,
        string? CurrentQuestion,
        int CurrentIndex,
        string? NextQuestion);

    /// <summary>Numbered lines of the scenario prompt, in order. Empty when the prompt has no list.</summary>
    internal static List<string> ParseQuestionList(string? scenarioPrompt)
    {
        var items = new List<string>();
        if (string.IsNullOrWhiteSpace(scenarioPrompt))
        {
            return items;
        }

        foreach (Match match in NumberedQuestionLine.Matches(scenarioPrompt))
        {
            var text = match.Groups[1].Value.Trim();
            if (text.Length == 0)
            {
                continue;
            }

            items.Add(text);
            if (items.Count >= MaxQuestions)
            {
                break;
            }
        }

        return items;
    }

    /// <summary>
    /// Decides the next step from the whole session. A scripted question counts as asked when an
    /// AI message matches it by key words, so paraphrases such as "Could you tell me the difference
    /// between INNER JOIN and LEFT JOIN?" are not treated as new questions.
    /// </summary>
    internal static InterviewStep Plan(IReadOnlyList<string> items, IReadOnlyList<ConversationMessage> history)
    {
        var progress = ComputeProgress(items, history);
        if (!progress.AnyAiMessage)
        {
            return new InterviewStep(InterviewStepKind.AskFirst, null, -1, items[0]);
        }

        var next = progress.NextIndex;
        if (next < 0)
        {
            return new InterviewStep(InterviewStepKind.Close, null, -1, null);
        }

        var nextQuestion = items[next];
        var ordered = progress.Ordered;
        if (ordered.Count == 0 || !IsUser(ordered[^1]) || progress.CurrentIndex < 0)
        {
            return new InterviewStep(InterviewStepKind.AskNext, null, -1, nextQuestion);
        }

        var current = progress.CurrentIndex;
        var currentQuestion = items[current];
        var last = ordered[^1].Message.Trim();
        var words = WordCount(last);

        if (words <= 12 && AdvancePattern.IsMatch(last))
        {
            return new InterviewStep(InterviewStepKind.AskNext, currentQuestion, current, nextQuestion);
        }

        if (words <= 12 && RepeatPattern.IsMatch(last))
        {
            return new InterviewStep(InterviewStepKind.RepeatCurrent, currentQuestion, current, nextQuestion);
        }

        var afterCurrent = ordered.Skip(progress.CurrentPosition + 1).ToList();
        var answeredSubstantively = afterCurrent.Any(m => IsUser(m) && IsSubstantive(m.Message));
        var followUpUsed = afterCurrent.Any(m => IsAi(m) && m.Message.Contains('?'));

        if (InterviewQuestionReview.IsNonAnswer(last) || words <= 2)
        {
            return answeredSubstantively
                ? new InterviewStep(InterviewStepKind.AskNext, currentQuestion, current, nextQuestion)
                : new InterviewStep(InterviewStepKind.Wait, currentQuestion, current, nextQuestion);
        }

        if (words >= 6 || followUpUsed || answeredSubstantively)
        {
            return new InterviewStep(InterviewStepKind.AskNext, currentQuestion, current, nextQuestion);
        }

        return new InterviewStep(InterviewStepKind.FollowUp, currentQuestion, current, nextQuestion);
    }

    /// <summary>Scripted instruction for the model for this turn only.</summary>
    internal static string BuildDirective(InterviewStep step)
    {
        return step.Kind switch
        {
            InterviewStepKind.AskFirst =>
                $"Your next step: open the interview in one short sentence, then ask this first question in plain words: \"{step.NextQuestion}\" Ask nothing else.",
            InterviewStepKind.AskNext =>
                $"Your next step: ask this interview question now, in one short sentence, in plain words: \"{step.NextQuestion}\" You may react first in at most three words, such as \"Thanks.\" Ask nothing else. Do not mention moving on or a next question.",
            InterviewStepKind.FollowUp =>
                $"Your next step: the candidate's last answer was short. Ask one brief follow-up about this question only, in one sentence: \"{step.CurrentQuestion}\" Do not ask a new question and do not repeat that question word for word.",
            InterviewStepKind.RepeatCurrent =>
                $"Your next step: the candidate asked you to repeat or could not hear you. Repeat this question once, word for word, in one short sentence: \"{step.CurrentQuestion}\" Ask nothing else.",
            InterviewStepKind.Wait =>
                "Your next step: the candidate only acknowledged or paused. Reply with one brief neutral line such as \"Take your time.\" Do not ask a question.",
            _ =>
                "Your next step: all scripted questions have been asked. If you have not yet invited the candidate to ask you one question, do so in one short sentence. If they already asked one, answer it briefly in character. Do not ask any scripted question again.",
        };
    }

    /// <summary>
    /// True when the reply is safe to speak for this step: it asks what the step needs, does not
    /// use stock phrases such as "move on", and does not return to a question already asked.
    /// </summary>
    internal static bool IsAcceptableReply(
        string reply,
        InterviewStep step,
        IReadOnlyList<string> items,
        IReadOnlyList<ConversationMessage> history)
    {
        if (string.IsNullOrWhiteSpace(reply) || StockPhrasePattern.IsMatch(reply))
        {
            return false;
        }

        var hasQuestion = reply.Contains('?');
        switch (step.Kind)
        {
            case InterviewStepKind.Wait:
                if (hasQuestion)
                {
                    return false;
                }

                break;
            case InterviewStepKind.Close:
                break;
            default:
                if (!hasQuestion)
                {
                    return false;
                }

                break;
        }

        var progress = ComputeProgress(items, history);
        var replyStems = Stems(reply);
        var allowedIndex = step.Kind is InterviewStepKind.FollowUp or InterviewStepKind.RepeatCurrent
            ? step.CurrentIndex
            : -1;

        for (var i = 0; i < items.Count; i++)
        {
            if (i == allowedIndex || !progress.Asked[i])
            {
                continue;
            }

            if (Covers(Stems(items[i]), replyStems))
            {
                return false;
            }
        }

        if (allowedIndex < 0 && ConversationAiService.ReplyRepeatsAskedQuestion(reply, history))
        {
            return false;
        }

        return true;
    }

    /// <summary>Deterministic line used when the model reply is not acceptable. Never a stock phrase.</summary>
    internal static string FallbackReply(InterviewStep step)
    {
        return step.Kind switch
        {
            InterviewStepKind.AskFirst => $"Let's begin. {step.NextQuestion}",
            InterviewStepKind.AskNext => step.NextQuestion ?? "Thank you, that's all the questions I have for today.",
            InterviewStepKind.FollowUp => step.NextQuestion ?? "Thank you, that's all the questions I have for today.",
            InterviewStepKind.RepeatCurrent => step.CurrentQuestion ?? "Thank you.",
            InterviewStepKind.Wait => "Take your time.",
            _ => "Thank you, that's all the questions I have for today.",
        };
    }

    /// <summary>Key words of a text, lowercased, without stop words, each cut to its first four letters.</summary>
    internal static HashSet<string> Stems(string text)
    {
        var stems = new HashSet<string>(StringComparer.Ordinal);
        var normalized = new string(text.ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : ' ').ToArray());
        foreach (var token in normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (StopWords.Contains(token))
            {
                continue;
            }

            stems.Add(token.Length > 4 ? token[..4] : token);
        }

        return stems;
    }

    /// <summary>
    /// True when the text contains enough of the expected key words. One key word is enough for a
    /// single-word expectation; otherwise three quarters of them must appear.
    /// </summary>
    internal static bool Covers(IReadOnlySet<string> expected, IReadOnlySet<string> text)
    {
        if (expected.Count == 0)
        {
            return false;
        }

        var needed = expected.Count == 1 ? 1 : (int)Math.Ceiling(expected.Count * 0.75);
        var found = expected.Count(stem => text.Contains(stem));
        return found >= needed;
    }

    /// <summary>Index of the scripted question an AI message is about, or null when none matches clearly.</summary>
    internal static int? MatchItem(string message, IReadOnlyList<string> items)
    {
        var messageStems = Stems(message);
        if (messageStems.Count == 0)
        {
            return null;
        }

        var best = -1;
        var bestRatio = 0d;
        var second = 0d;
        for (var i = 0; i < items.Count; i++)
        {
            var itemStems = Stems(items[i]);
            if (itemStems.Count == 0)
            {
                continue;
            }

            var ratio = (double)itemStems.Count(stem => messageStems.Contains(stem)) / itemStems.Count;
            if (ratio > bestRatio)
            {
                second = bestRatio;
                bestRatio = ratio;
                best = i;
            }
            else if (ratio > second)
            {
                second = ratio;
            }
        }

        return best >= 0 && bestRatio >= MatchThreshold && bestRatio > second ? best : null;
    }

    private sealed record Progress(
        List<ConversationMessage> Ordered,
        bool[] Asked,
        int NextIndex,
        int CurrentIndex,
        int CurrentPosition,
        bool AnyAiMessage);

    private static Progress ComputeProgress(IReadOnlyList<string> items, IReadOnlyList<ConversationMessage> history)
    {
        var ordered = history.OrderBy(m => m.CreatedAt).ToList();
        var asked = new bool[items.Count];
        var currentIndex = -1;
        var currentPosition = -1;
        var anyAi = false;

        for (var position = 0; position < ordered.Count; position++)
        {
            var message = ordered[position];
            if (!IsAi(message) || string.IsNullOrWhiteSpace(message.Message))
            {
                continue;
            }

            anyAi = true;
            if (MatchItem(message.Message, items) is int index)
            {
                asked[index] = true;
                currentIndex = index;
                currentPosition = position;
            }
        }

        var next = Array.FindIndex(asked, a => !a);
        return new Progress(ordered, asked, next, currentIndex, currentPosition, anyAi);
    }

    private static bool IsAi(ConversationMessage message)
        => message.SenderType.Equals("AI", StringComparison.OrdinalIgnoreCase);

    private static bool IsUser(ConversationMessage message)
        => message.SenderType.Equals("User", StringComparison.OrdinalIgnoreCase);

    private static bool IsSubstantive(string text)
        => WordCount(text) >= 6 && !InterviewQuestionReview.IsNonAnswer(text);

    private static int WordCount(string text)
        => text.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Length;
}
