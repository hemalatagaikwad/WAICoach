using System.Text.RegularExpressions;
using WaiCoach.Api.DTOs;
using WaiCoach.Api.Entities;

namespace WaiCoach.Api.Services;

/// <summary>
/// Splits an interview transcript into questions and answers, so each answer can be graded on
/// its own. The coach often asks the same question more than once, so repeats are merged into
/// one item. Replies such as "can you repeat?" are not treated as answers.
/// </summary>
internal static class InterviewQuestionReview
{
    /// <summary>Upper bound so a very long interview cannot make the grading request too large.</summary>
    internal const int MaxQuestions = 40;

    internal const string Correct = "Correct";
    internal const string PartlyCorrect = "Partly correct";
    internal const string Incorrect = "Incorrect";
    internal const string Unclear = "Unclear";
    internal const string NotAnswered = "Not answered";

    private static readonly Regex NonAnswerPattern = new(
        @"\b(repeat|hear me|can you hear|can't hear|cannot hear|not able to hear|say that again|say again|sing it again|can you see|thank you|thanks)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex LeadingAcknowledgement = new(
        @"^\s*((thanks|thank you|okay|ok|alright|right|good|great|got it|understood|interesting|sure|nice)(\s+(that|for that|for sharing|for your answer))?\s*[,.!;:-]+\s*)+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly HashSet<string> FillerOnly = new(StringComparer.OrdinalIgnoreCase)
    {
        "hello", "hi", "ok", "okay", "yes", "yeah", "yep", "sure", "hmm", "uh", "um", "go ahead",
        "bye", "goodbye", "thanks", "thank you"
    };

    internal sealed class QuestionTurn
    {
        public int Index { get; set; }
        public string Question { get; init; } = string.Empty;
        public DateTime? NextQuestionAt { get; set; }
        public List<string> Answers { get; } = new();

        public string LearnerAnswer => string.Join(" ", Answers);
    }

    internal static List<QuestionTurn> BuildQuestionTurns(IReadOnlyList<ConversationMessage> transcript)
    {
        var turns = new List<QuestionTurn>();
        var indexByKey = new Dictionary<string, QuestionTurn>(StringComparer.Ordinal);
        QuestionTurn? current = null;

        foreach (var message in transcript.OrderBy(m => m.CreatedAt))
        {
            if (string.IsNullOrWhiteSpace(message.Message))
            {
                continue;
            }

            if (message.SenderType.Equals("AI", StringComparison.OrdinalIgnoreCase))
            {
                if (!message.Message.Contains('?'))
                {
                    // A statement such as "Go ahead" does not change which question is open.
                    continue;
                }

                var questionText = StripAcknowledgement(message.Message.Trim());
                var key = NormalizeQuestion(questionText);
                if (!indexByKey.TryGetValue(key, out var turn))
                {
                    if (current is not null)
                    {
                        current.NextQuestionAt = message.CreatedAt;
                    }

                    if (turns.Count >= MaxQuestions)
                    {
                        current = null;
                        continue;
                    }

                    turn = new QuestionTurn
                    {
                        Index = turns.Count + 1,
                        Question = questionText
                    };
                    turns.Add(turn);
                    indexByKey[key] = turn;
                }

                current = turn;
                continue;
            }

            if (current is null || !message.SenderType.Equals("User", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (IsNonAnswer(message.Message))
            {
                continue;
            }

            current.Answers.Add(message.Message.Trim());
        }

        var kept = turns.Where(KeepForReview).ToList();
        for (var i = 0; i < kept.Count; i++)
        {
            kept[i].Index = i + 1;
        }

        return kept;
    }

    /// <summary>
    /// A question the coach spoke and then left before the learner could answer is not graded.
    /// Invitations such as "do you have a question for me?" are not graded either.
    /// </summary>
    internal static bool KeepForReview(QuestionTurn turn)
    {
        if (IsMetaQuestion(turn.Question))
        {
            return false;
        }

        if (IsSubstantiveAnswer(turn.LearnerAnswer))
        {
            return true;
        }

        return turn.NextQuestionAt is null;
    }

    internal static bool IsMetaQuestion(string question)
    {
        var text = question.ToLowerInvariant();
        return text.Contains("ask me", StringComparison.Ordinal)
            || text.Contains("your question", StringComparison.Ordinal)
            || text.Contains("one question", StringComparison.Ordinal)
            || text.Contains("other question", StringComparison.Ordinal);
    }

    internal static bool IsSubstantiveAnswer(string answer)
    {
        if (string.IsNullOrWhiteSpace(answer) || IsNonAnswer(answer))
        {
            return false;
        }

        var lower = answer.ToLowerInvariant();
        if (lower.Contains("don't know", StringComparison.Ordinal)
            || lower.Contains("do not know", StringComparison.Ordinal)
            || lower.Contains("not able to answer", StringComparison.Ordinal))
        {
            return true;
        }

        return answer.Trim().Length >= 20;
    }

    internal static bool IsNonAnswer(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return true;
        }

        if (NonAnswerPattern.IsMatch(trimmed))
        {
            return true;
        }

        var stripped = new string(trimmed.ToLowerInvariant().Where(ch => char.IsLetterOrDigit(ch) || ch == ' ').ToArray())
            .Trim();
        return FillerOnly.Contains(stripped);
    }

    /// <summary>
    /// Builds the per-question list that is stored and shown. A question with no answer is
    /// Not answered without asking the model. A question the model did not return is Unclear.
    /// </summary>
    internal static List<QuestionReviewDto> Merge(
        IReadOnlyList<QuestionTurn> turns,
        IReadOnlyList<QuestionJudgementResponse> judgements)
    {
        var byIndex = judgements
            .GroupBy(j => j.Index)
            .ToDictionary(g => g.Key, g => g.First());

        var reviews = new List<QuestionReviewDto>();
        foreach (var turn in turns)
        {
            var answer = turn.LearnerAnswer;
            if (byIndex.TryGetValue(turn.Index, out var judgement))
            {
                reviews.Add(new QuestionReviewDto
                {
                    Index = turn.Index,
                    Question = turn.Question,
                    LearnerAnswer = answer,
                    Verdict = answer.Length == 0 ? NotAnswered : NormalizeVerdict(judgement.Verdict),
                    Reason = answer.Length == 0
                        ? "No answer was given to this question."
                        : judgement.Reason.Trim(),
                    BetterAnswer = answer.Length == 0 || NormalizeVerdict(judgement.Verdict) == Correct
                        ? string.Empty
                        : judgement.BetterAnswer.Trim()
                });
                continue;
            }

            reviews.Add(new QuestionReviewDto
            {
                Index = turn.Index,
                Question = turn.Question,
                LearnerAnswer = answer,
                Verdict = answer.Length == 0 ? NotAnswered : Unclear,
                Reason = answer.Length == 0
                    ? "No answer was given to this question."
                    : "This question was not reviewed. Check the transcript.",
                BetterAnswer = string.Empty
            });
        }

        return reviews;
    }

    internal static string NormalizeVerdict(string? verdict)
        => (verdict ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "correct" => Correct,
            "partly correct" or "partially correct" or "partial" => PartlyCorrect,
            "incorrect" or "wrong" => Incorrect,
            "not answered" or "no answer" => NotAnswered,
            _ => Unclear
        };

    /// <summary>
    /// Removes a leading reaction such as "Thanks, " from a coach line, so "Thanks, what is an index?"
    /// is shown and matched as "What is an index?". A line that is only a reaction is kept as it is.
    /// </summary>
    internal static string StripAcknowledgement(string text)
    {
        var stripped = LeadingAcknowledgement.Replace(text, string.Empty, 1).Trim();
        if (stripped.Length == 0)
        {
            return text;
        }

        return char.ToUpperInvariant(stripped[0]) + stripped[1..];
    }

    internal static string NormalizeQuestion(string text)
    {
        var chars = text.ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : ' ').ToArray();
        return string.Join(' ', new string(chars).Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
