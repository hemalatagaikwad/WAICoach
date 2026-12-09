using System.Text.RegularExpressions;

// Shared with WaiCoach.Api (linked file) so the Teams live worker and the 1:1 Graph call
// use the same timing and yes/no rules. Keep this file free of worker or API dependencies.
namespace WaiCoach.TeamsLiveMediaWorker.Services;

public enum CheckInAction
{
    /// <summary>Nothing to do yet.</summary>
    None,

    /// <summary>The scheduled time has passed. Ask the learner whether to continue.</summary>
    AskToContinue,

    /// <summary>The learner already used all extensions. End the session.</summary>
    EndForTimeLimit,

    /// <summary>The learner did not answer in time. End the session.</summary>
    EndNoAnswer,
}

public enum CheckInAnswer
{
    Continue,
    End,
    Unclear,
}

/// <summary>
/// Timing and yes/no rules for the "continue after the scheduled end?" question in Teams voice.
/// No audio or Teams code here, so it can be tested directly.
/// </summary>
public sealed class MeetingCheckIn
{
    private const int MaxUnclearAnswers = 2;

    private static readonly Regex NegativeWords = new(
        @"\b(no|nope|nah|not|don't|dont|stop|end|finish|done|goodbye|bye|enough|that's all|thats all)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex AffirmativeWords = new(
        @"\b(yes|yeah|yep|yup|sure|continue|keep going|go on|okay|ok|please|absolutely|definitely|of course)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private readonly TimeSpan _extension;
    private readonly int _maxExtensions;
    private readonly TimeSpan _answerTimeout;

    private DateTime _nextAskUtc;
    private DateTime? _askedAtUtc;
    private int _extensionsGranted;
    private int _unclearAnswers;

    public MeetingCheckIn(DateTime scheduledEndUtc, TimeSpan extension, int maxExtensions, TimeSpan answerTimeout)
    {
        _nextAskUtc = scheduledEndUtc;
        _extension = extension;
        _maxExtensions = maxExtensions;
        _answerTimeout = answerTimeout;
    }

    public bool IsAwaitingAnswer => _askedAtUtc is not null;

    public int ExtensionsGranted => _extensionsGranted;

    /// <summary>Checked on a timer or at an idle point. Returns what the caller should do at <paramref name="nowUtc"/>.</summary>
    public CheckInAction Tick(DateTime nowUtc)
    {
        if (_askedAtUtc is { } askedAt)
        {
            return nowUtc - askedAt >= _answerTimeout ? CheckInAction.EndNoAnswer : CheckInAction.None;
        }

        if (nowUtc < _nextAskUtc)
        {
            return CheckInAction.None;
        }

        return _extensionsGranted >= _maxExtensions
            ? CheckInAction.EndForTimeLimit
            : CheckInAction.AskToContinue;
    }

    /// <summary>Call when the question is being spoken, so the answer window starts then.</summary>
    public void MarkAsked(DateTime nowUtc) => _askedAtUtc = nowUtc;

    /// <summary>
    /// Interprets the learner's reply. On <see cref="CheckInAnswer.Continue"/>, the next question is
    /// scheduled one extension later. On <see cref="CheckInAnswer.Unclear"/>, the caller should ask again.
    /// </summary>
    public CheckInAnswer Answer(string? transcript, DateTime nowUtc)
    {
        _askedAtUtc = null;
        var answer = ClassifyAnswer(transcript);

        switch (answer)
        {
            case CheckInAnswer.Continue:
                _extensionsGranted++;
                _unclearAnswers = 0;
                _nextAskUtc = nowUtc + _extension;
                return CheckInAnswer.Continue;

            case CheckInAnswer.End:
                return CheckInAnswer.End;

            default:
                _unclearAnswers++;
                return _unclearAnswers >= MaxUnclearAnswers ? CheckInAnswer.End : CheckInAnswer.Unclear;
        }
    }

    /// <summary>
    /// Any "no"-type word wins over "yes"-type words, so a reply such as "no, keep going" ends the call.
    /// Ending early is the safer default because feedback is still generated.
    /// </summary>
    internal static CheckInAnswer ClassifyAnswer(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return CheckInAnswer.Unclear;
        }

        var normalized = text.Trim().Replace('\u2019', '\'');
        if (NegativeWords.IsMatch(normalized))
        {
            return CheckInAnswer.End;
        }

        return AffirmativeWords.IsMatch(normalized)
            ? CheckInAnswer.Continue
            : CheckInAnswer.Unclear;
    }
}

/// <summary>Spoken check-in lines for both the Teams live worker and the 1:1 Graph call.</summary>
public static class CheckInPrompts
{
    public static string Ask(int minutes)
        => $"Our scheduled time is up. Would you like to continue for another {minutes} minutes? Please say yes or no.";

    public static string AskAgain(int minutes)
        => $"Sorry, I did not catch that. Would you like to continue for {minutes} more minutes? Please say yes or no.";

    public static string Extended(int minutes)
        => $"Great, we will continue for {minutes} more minutes.";

    public const string Goodbye = "Thank you for your time today. Goodbye.";

    public const string TimeLimit =
        "We have reached the time limit for this session. Thank you for your time today. Goodbye.";

    public const string NoAnswer =
        "I did not hear a reply, so I will end our session now. Thank you. Goodbye.";
}
