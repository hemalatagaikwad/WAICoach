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

    private static readonly Regex IntroSkipPattern = new(
        @"\b(move on|ask me|ask the question|ask something|please ask|ask the first question)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex ExpectedLinePattern = new(
        @"^\s*expected\s*:\s*(.+?)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex AdvancePattern = new(
        @"\b(move on|next question|next one|ask me|ask the question|ask something|please ask|start|ready|continue)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex RepeatPattern = new(
        @"\b(repeat|say that again|say again|can't hear|cannot hear|couldn't hear|could not hear|didn't hear|did not hear)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // The learner checks that the coach is still there ("Hello?", "can you hear me?").
    private static readonly Regex PresencePattern = new(
        @"^\W*(hello|hi|hey)\W*$|\b(hear me|can you hear|are you there|is anyone there|you there)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // A short question to the coach about the interview question itself.
    private static readonly Regex ClarifyPattern = new(
        @"^\W*(so\s+)?(which|what do you mean|how|can i|can we|do i|should i|could you|can you|is it|are you|you mean|sorry)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly string[] ContinueLines =
    [
        "Please go on.",
        "Okay, go ahead.",
        "I'm listening."
    ];

    private static readonly Regex StockPhrasePattern = new(
        @"\b(move on|next new question|next question)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex InvitationPattern = new(
        @"\b(any questions|questions for me|anything (you|else) (want|would like) to ask|want to ask me)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex ClosingPattern = new(
        @"\b(that.{0,2}s all the questions|that is all the questions|thank you for your time|goodbye|good bye)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex GiveUpPattern = new(
        @"\b(not able to answer|unable to answer|don'?t know|do not know|no idea|skip|pass)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex TeachingPattern = new(
        @"\b(the correct answer|correct answer is|the right answer is|the answer is)\b",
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
        Greet,
        Introduce,
        AskFirst,
        AskNext,
        FollowUp,
        Judge,
        RepeatCurrent,
        Wait,
        Continue,
        Present,
        Clarify,
        Close,
        Farewell,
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
    /// Key points for each numbered question, taken from an "Expected:" line placed under that question.
    /// The list lines up with <see cref="ParseQuestionList"/>. A question without an Expected line has null.
    /// </summary>
    internal static List<string?> ParseExpectedPoints(string? scenarioPrompt)
    {
        var points = new List<string?>();
        if (string.IsNullOrWhiteSpace(scenarioPrompt))
        {
            return points;
        }

        foreach (var line in scenarioPrompt.Replace("\r\n", "\n").Split('\n'))
        {
            if (NumberedQuestionLine.IsMatch(line))
            {
                if (points.Count < MaxQuestions)
                {
                    points.Add(null);
                }

                continue;
            }

            var match = ExpectedLinePattern.Match(line);
            if (match.Success && points.Count > 0)
            {
                points[^1] = match.Groups[1].Value.Trim();
            }
        }

        return points;
    }

    /// <summary>
    /// Removes the Expected lines from the prompt text sent to the model in general guidance. The key
    /// points are passed only for the question being judged, so they are never listed for every question.
    /// </summary>
    internal static string? StripExpectedPoints(string? scenarioPrompt)
    {
        if (string.IsNullOrWhiteSpace(scenarioPrompt))
        {
            return scenarioPrompt;
        }

        var kept = scenarioPrompt
            .Replace("\r\n", "\n")
            .Split('\n')
            .Where(line => !ExpectedLinePattern.IsMatch(line));
        return string.Join('\n', kept);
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
            return new InterviewStep(InterviewStepKind.Greet, null, -1, items[0]);
        }

        // Introduction phase: the coach has greeted, but no scripted question has been asked yet.
        // The first scripted question waits until the candidate has introduced themselves.
        if (progress.Asked.All(asked => !asked))
        {
            if (!IsUser(progress.Ordered[^1]))
            {
                return new InterviewStep(InterviewStepKind.Introduce, null, -1, items[0]);
            }

            var introText = progress.Ordered[^1].Message.Trim();
            var introWords = WordCount(introText);
            var introduced = introWords >= 4 && !InterviewQuestionReview.IsNonAnswer(introText);
            var skipIntro = introWords <= 12 && IntroSkipPattern.IsMatch(introText);
            return introduced || skipIntro
                ? new InterviewStep(InterviewStepKind.AskFirst, null, -1, items[0])
                : new InterviewStep(InterviewStepKind.Introduce, null, -1, items[0]);
        }

        var next = progress.NextIndex;
        if (next < 0)
        {
            // All scripted questions are done. The coach first invites the candidate to ask questions,
            // then says goodbye once the candidate has replied. The call ends after that goodbye.
            var lastCoach = progress.Ordered.LastOrDefault(m => IsAi(m) && !string.IsNullOrWhiteSpace(m.Message));
            var afterInvitation = lastCoach is not null
                && (IsClosingLine(lastCoach.Message) || IsQuestionInvitation(lastCoach.Message));
            return new InterviewStep(
                afterInvitation ? InterviewStepKind.Farewell : InterviewStepKind.Close,
                null,
                -1,
                null);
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

        // Messages after the current question. The last one is the candidate's reply being handled now.
        var afterCurrent = ordered.Skip(progress.CurrentPosition + 1).ToList();
        var answeredBefore = afterCurrent.Take(afterCurrent.Count - 1).Any(m => IsUser(m) && IsSubstantive(m.Message));
        var followUpUsed = afterCurrent.Any(m => IsAi(m) && m.Message.Contains('?'));

        // "Hello?" or "can you hear me?": a real interviewer answers that first. The question is
        // asked again only if the candidate has not started answering it.
        if (words <= 12 && PresencePattern.IsMatch(last))
        {
            return new InterviewStep(
                InterviewStepKind.Present,
                answeredBefore ? null : currentQuestion,
                current,
                nextQuestion);
        }

        // A short question about the question itself ("Which example?"): answer it, then ask it again simply.
        if (words <= 8
            && last.Contains('?')
            && ClarifyPattern.IsMatch(last)
            && !answeredBefore
            && !followUpUsed
            && !InterviewQuestionReview.IsNonAnswer(last)
            && !GiveUpPattern.IsMatch(last))
        {
            return new InterviewStep(InterviewStepKind.Clarify, currentQuestion, current, nextQuestion);
        }

        if (InterviewQuestionReview.IsNonAnswer(last) || words <= 2)
        {
            return answeredBefore
                ? new InterviewStep(InterviewStepKind.AskNext, currentQuestion, current, nextQuestion)
                : new InterviewStep(InterviewStepKind.Wait, currentQuestion, current, nextQuestion);
        }

        // A pause can split one spoken answer across the next questions. When this reply is still
        // about an earlier question, or it follows another reply that missed its question, stay put.
        if (IsSplitContinuation(items, ordered, progress, current, currentQuestion, last))
        {
            return new InterviewStep(InterviewStepKind.Continue, currentQuestion, current, nextQuestion);
        }

        if (words >= 6)
        {
            // First real answer to this question: the coach judges it and either probes or moves on.
            // After a probe has been asked and answered, the coach moves on.
            return !followUpUsed && !answeredBefore
                ? new InterviewStep(InterviewStepKind.Judge, currentQuestion, current, nextQuestion)
                : new InterviewStep(InterviewStepKind.AskNext, currentQuestion, current, nextQuestion);
        }

        // Short answer (3 to 5 words): one follow-up on the same question, then move on.
        return !followUpUsed && !answeredBefore
            ? new InterviewStep(InterviewStepKind.FollowUp, currentQuestion, current, nextQuestion)
            : new InterviewStep(InterviewStepKind.AskNext, currentQuestion, current, nextQuestion);
    }

    /// <summary>
    /// True when every scripted question has been asked and the latest coach line already is the
    /// closing line. The interview is over at that point, so the call can end.
    /// </summary>
    internal static bool IsClosingDelivered(IReadOnlyList<string> items, IReadOnlyList<ConversationMessage> history)
    {
        var progress = ComputeProgress(items, history);
        if (progress.NextIndex >= 0)
        {
            return false;
        }

        var lastAi = progress.Ordered.LastOrDefault(m => IsAi(m) && !string.IsNullOrWhiteSpace(m.Message));
        return lastAi is not null && IsClosingLine(lastAi.Message);
    }

    /// <summary>True when a coach line closes the interview (for example "that's all the questions" or "goodbye").</summary>
    internal static bool IsClosingLine(string? text)
        => !string.IsNullOrWhiteSpace(text) && !text.Contains('?') && ClosingPattern.IsMatch(text);

    /// <summary>True when the coach invites the candidate to ask questions, for example "Do you have any questions for me?"</summary>
    internal static bool IsQuestionInvitation(string? text)
        => !string.IsNullOrWhiteSpace(text) && text.Contains('?') && InvitationPattern.IsMatch(text);

    /// <summary>Scripted instruction for the model for this turn only.</summary>
    internal static string BuildDirective(InterviewStep step, string? expectedPoints = null)
    {
        var hasPoints = !string.IsNullOrWhiteSpace(expectedPoints);

        if (step.Kind == InterviewStepKind.Judge)
        {
            var judge = hasPoints
                ? $"Your next step: the candidate has just answered this question: \"{step.CurrentQuestion}\" " +
                  $"Judge the answer against these key points, which are private: {expectedPoints}. " +
                  "Never read the key points out or reveal them. " +
                  "First check that the answer is about this question. A long answer is not automatically correct. " +
                  $"If it is on topic and covers the main points, give a brief neutral reaction (at most three words, and do not say it is correct if it is not), then ask this next question instead: \"{step.NextQuestion}\" " +
                  "If it is off topic (it describes a different concept or does not answer this question), misses a key point, or is only a definition, do not say thanks and do not move on: ask one short question that asks again for the missing part of this same question in plain words, without naming the answer, and ask nothing else. "
                : $"Your next step: the candidate has just answered this question: \"{step.CurrentQuestion}\" " +
                  "First check that the answer is about this question and is correct. A long answer is not automatically correct. " +
                  $"If it is on topic, correct and reasonably complete, give a brief neutral reaction (at most three words, and do not say it is correct if it is not), then ask this next question instead: \"{step.NextQuestion}\" " +
                  "If it is off topic (it describes a different concept or does not answer this question), wrong, incomplete, or only a definition, do not say thanks and do not move on: ask one short question about the missing part of this same question, for example asking for one example, and ask nothing else. ";
            return judge + "Never reveal or teach the correct answer. Do not say you will move on. Do not repeat any earlier question.";
        }

        if (step.Kind == InterviewStepKind.FollowUp && hasPoints)
        {
            return
                $"Your next step: the candidate's last answer was short. Ask one brief follow-up about this question, aimed at the missing key point, in one sentence, without naming the answer: \"{step.CurrentQuestion}\" " +
                $"Key points, which are private: {expectedPoints}. Do not ask a new question and do not repeat that question word for word.";
        }

        return step.Kind switch
        {
            InterviewStepKind.Greet =>
                "Your next step: this is the start of the interview. Greet the candidate in one short sentence as the interviewer, then ask them to briefly introduce themselves in their own words, for example their name and recent work. Do not ask any technical question yet.",
            InterviewStepKind.Introduce =>
                "Your next step: the candidate has not introduced themselves yet. Politely ask them once more to briefly introduce themselves in their own words, for example their name and recent work. Do not ask any technical question yet.",
            InterviewStepKind.AskFirst =>
                $"Your next step: the candidate has introduced themselves. Briefly acknowledge it in one short phrase, then ask this first question in plain words: \"{step.NextQuestion}\" Ask nothing else.",
            InterviewStepKind.AskNext =>
                $"Your next step: ask this interview question now, in one short sentence, in plain words: \"{step.NextQuestion}\" You may react first in at most three words, such as \"Thanks.\" Ask nothing else. Do not mention moving on or a next question.",
            InterviewStepKind.FollowUp =>
                $"Your next step: the candidate's last answer was short. Ask one brief follow-up about this question only, in one sentence: \"{step.CurrentQuestion}\" Do not ask a new question and do not repeat that question word for word.",
            InterviewStepKind.RepeatCurrent =>
                $"Your next step: the candidate asked you to repeat or could not hear you. Repeat this question once, word for word, in one short sentence: \"{step.CurrentQuestion}\" Ask nothing else.",
            InterviewStepKind.Wait =>
                "Your next step: the candidate only acknowledged or paused. Reply with one brief neutral line such as \"Take your time.\" Do not ask a question.",
            InterviewStepKind.Continue =>
                "Your next step: the candidate is still answering an earlier question. Say only a very short phrase such as \"Please go on.\" Do not ask a question.",
            InterviewStepKind.Clarify =>
                $"Your next step: the candidate asked you a short question about this interview question: \"{step.CurrentQuestion}\" Answer it in one short sentence as the interviewer, without giving away the answer, then ask the question again in simpler words. Ask nothing else.",
            InterviewStepKind.Farewell =>
                "Your next step: the interview is ending. If the candidate asked you a question, answer it briefly in character in one sentence. Then say goodbye in one short sentence. Do not ask any question.",
            _ =>
                "Your next step: all scripted questions have been asked. Thank the candidate for their answers in one short phrase, then ask one short question inviting them to ask you anything. Ask nothing else and do not say goodbye yet.",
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
            case InterviewStepKind.Continue:
                if (hasQuestion)
                {
                    return false;
                }

                break;
            case InterviewStepKind.Farewell:
                break;
            default:
                if (!hasQuestion)
                {
                    return false;
                }

                break;
        }

        if (step.Kind is InterviewStepKind.Judge or InterviewStepKind.Clarify && TeachingPattern.IsMatch(reply))
        {
            return false;
        }

        // Before the introduction, no scripted question may be asked.
        if (step.Kind is InterviewStepKind.Greet or InterviewStepKind.Introduce
            && items.Any(item => Covers(Stems(item), Stems(reply))))
        {
            return false;
        }

        var progress = ComputeProgress(items, history);
        var replyStems = Stems(reply);
        var allowedIndex = step.Kind is InterviewStepKind.FollowUp or InterviewStepKind.RepeatCurrent
            or InterviewStepKind.Judge or InterviewStepKind.Clarify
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
            InterviewStepKind.Greet =>
                "Hello, welcome. Thank you for joining. Could you please briefly introduce yourself?",
            InterviewStepKind.Introduce =>
                "Could you please briefly introduce yourself?",
            InterviewStepKind.AskFirst => $"Thanks for that. {step.NextQuestion}",
            InterviewStepKind.AskNext => step.NextQuestion ?? "Thank you, that's all the questions I have for today.",
            InterviewStepKind.FollowUp => step.NextQuestion ?? "Thank you, that's all the questions I have for today.",
            InterviewStepKind.Judge => step.NextQuestion ?? "Thank you, that's all the questions I have for today.",
            InterviewStepKind.RepeatCurrent => step.CurrentQuestion ?? "Thank you.",
            InterviewStepKind.Wait => "Take your time.",
            InterviewStepKind.Continue => ContinueLines[0],
            InterviewStepKind.Present => string.IsNullOrWhiteSpace(step.CurrentQuestion)
                ? "Yes, I can hear you. Please go ahead."
                : $"Yes, I can hear you. {step.CurrentQuestion}",
            InterviewStepKind.Clarify => $"Of course. {step.CurrentQuestion}",
            InterviewStepKind.Close => "Thank you for your answers. Do you want to ask me anything?",
            InterviewStepKind.Farewell => "Thank you for your time today. Goodbye.",
            _ => "Thank you, that's all the questions I have for today. Goodbye.",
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

    /// <summary>
    /// True when the coach should not say "Take your time." again right after saying it. That is the
    /// only silent step. Every other reply is spoken, so the learner is never left wondering.
    /// Used for spoken replies only.
    /// </summary>
    internal static bool IsSilentStep(InterviewStep step, IReadOnlyList<ConversationMessage> history)
    {
        if (step.Kind != InterviewStepKind.Wait)
        {
            return false;
        }

        var lastAi = history.Where(m => IsAi(m)).OrderBy(m => m.CreatedAt).LastOrDefault();
        return lastAi is not null
            && lastAi.Message.Trim().Equals("Take your time.", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when the answer uses a key word from the question.</summary>
    internal static bool SharesTopic(string question, string answer)
    {
        var questionStems = Stems(question);
        if (questionStems.Count == 0)
        {
            return false;
        }

        var answerStems = Stems(answer);
        return questionStems.Any(stem => answerStems.Contains(stem));
    }

    /// <summary>
    /// True when this reply is leftover speech from an earlier answer. One reply that simply
    /// does not repeat the question's words is left for the judge, so a real paraphrase can move on.
    /// </summary>
    private static bool IsSplitContinuation(
        IReadOnlyList<string> items,
        List<ConversationMessage> ordered,
        Progress progress,
        int current,
        string currentQuestion,
        string last)
    {
        if (SharesTopic(currentQuestion, last))
        {
            return false;
        }

        // At most three "go on" lines in a row, so the coach never keeps the learner on an old question.
        var recentCoachLines = ordered.Where(m => IsAi(m)).TakeLast(3).ToList();
        if (recentCoachLines.Count == 3 && recentCoachLines.All(m => IsContinueLine(m.Message)))
        {
            return false;
        }

        // Only a clear sign counts: the reply uses words from an earlier question, for example the
        // rest of an answer the learner was still giving when the coach moved on.
        for (var i = 0; i < current; i++)
        {
            if (SharesTopic(items[i], last))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A short spoken "go on" line. The line changes so the coach does not sound like a script.</summary>
    internal static string ContinueReply(IReadOnlyList<ConversationMessage> history)
    {
        var used = history.Count(m => IsAi(m) && IsContinueLine(m.Message));
        return ContinueLines[used % ContinueLines.Length];
    }

    internal static bool IsContinueLine(string? text)
        => !string.IsNullOrWhiteSpace(text)
            && ContinueLines.Any(line => line.Equals(text.Trim(), StringComparison.OrdinalIgnoreCase));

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

                // A follow-up about the same question keeps the position of the original question,
                // so the planner can tell that a probe was already asked.
                if (index != currentIndex)
                {
                    currentIndex = index;
                    currentPosition = position;
                }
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
