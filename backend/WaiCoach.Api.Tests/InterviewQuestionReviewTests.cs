using WaiCoach.Api.DTOs;
using WaiCoach.Api.Entities;
using WaiCoach.Api.Services;

namespace WaiCoach.Api.Tests;

public class InterviewQuestionReviewTests
{
    [Fact]
    public void RepeatedQuestion_IsMergedIntoOneItem_AndKeepsAllReplies()
    {
        var transcript = new List<ConversationMessage>
        {
            Msg("AI", "What is one object created from a class?", 0),
            Msg("User", "Located instead of that is called object.", 1),
            Msg("AI", "What is one object created from a class?", 2),
            Msg("User", "An instance of the class, like a user.", 3)
        };

        var turns = InterviewQuestionReview.BuildQuestionTurns(transcript);

        Assert.Single(turns);
        Assert.Equal(1, turns[0].Index);
        Assert.Equal(
            "Located instead of that is called object. An instance of the class, like a user.",
            turns[0].LearnerAnswer);
    }

    [Fact]
    public void LeadingThanks_IsRemovedFromStoredQuestion()
    {
        var transcript = new List<ConversationMessage>
        {
            Msg("AI", "Thanks, what is the difference between an INNER JOIN and a LEFT JOIN?", 0),
            Msg("User", "INNER JOIN returns only the rows that match in both tables.", 1)
        };

        var turns = InterviewQuestionReview.BuildQuestionTurns(transcript);

        Assert.Single(turns);
        Assert.Equal("What is the difference between an INNER JOIN and a LEFT JOIN?", turns[0].Question);
    }

    [Fact]
    public void ReactionOnly_IsKeptAsItIs()
    {
        Assert.Equal("Thanks.", InterviewQuestionReview.StripAcknowledgement("Thanks."));
    }

    [Fact]
    public void RepeatRequests_AreNotCountedAsAnswers()
    {
        var transcript = new List<ConversationMessage>
        {
            Msg("AI", "Write the SQL for employees in Engineering?", 0),
            Msg("User", "Can you repeat?", 1),
            Msg("AI", "Write the SQL for employees in Engineering?", 2),
            Msg("User", "Right. I'm not able to hear you. Can you repeat?", 3),
            Msg("AI", "Write the SQL for employees in Engineering?", 4),
            Msg("User", "SELECT * FROM Employees WHERE Dept = 'Engineering';", 5)
        };

        var turns = InterviewQuestionReview.BuildQuestionTurns(transcript);

        Assert.Single(turns);
        Assert.Equal("SELECT * FROM Employees WHERE Dept = 'Engineering';", turns[0].LearnerAnswer);
    }

    [Theory]
    [InlineData("")]
    [InlineData("OK.")]
    [InlineData("Hello.")]
    [InlineData("Thank you.")]
    [InlineData("Can you hear me?")]
    public void FillerAndGreetings_AreNotAnswers(string text)
    {
        Assert.True(InterviewQuestionReview.IsNonAnswer(text));
    }

    [Theory]
    [InlineData("Maybe the subclass overrides it.")]
    [InlineData("A repeated method name with different parameters.")]
    [InlineData("Uh, methods.")]
    public void RealAnswers_AreNotMistakenForNonAnswers(string text)
    {
        Assert.False(InterviewQuestionReview.IsNonAnswer(text));
    }

    [Fact]
    public void ShortFragment_BeforeTheNextQuestion_IsNotGraded()
    {
        var transcript = new List<ConversationMessage>
        {
            Msg("AI", "What is a class, and what is an object?", 0),
            Msg("User", "Sadie.", 5),
            Msg("AI", "What is encapsulation, and can you give one login-form example?", 7),
            Msg("User", "A class is a blueprint and an object is an instance of that class.", 20)
        };

        var turns = InterviewQuestionReview.BuildQuestionTurns(transcript);

        Assert.Single(turns);
        Assert.Equal("What is encapsulation, and can you give one login-form example?", turns[0].Question);
        Assert.Contains("blueprint", turns[0].LearnerAnswer);
    }

    [Fact]
    public void CompleteAnswer_IsKept_WhenTheCoachMovesOnImmediately()
    {
        var transcript = new List<ConversationMessage>
        {
            Msg("AI", "What is the difference between an interface and an abstract class?", 0),
            Msg("User", "An interface is a contract and an abstract class can contain a method body.", 25),
            Msg("AI", "What is inheritance, and when would you avoid it?", 26)
        };

        var turns = InterviewQuestionReview.BuildQuestionTurns(transcript);

        Assert.Contains(turns, turn => turn.Question.StartsWith("What is the difference", StringComparison.Ordinal));
    }

    [Fact]
    public void InvitationToAskAQuestion_IsNotGraded()
    {
        var transcript = new List<ConversationMessage>
        {
            Msg("AI", "Would you like to ask me one question?", 0),
            Msg("User", "How was my interview?", 8)
        };

        var turns = InterviewQuestionReview.BuildQuestionTurns(transcript);

        Assert.Empty(turns);
    }

    [Fact]
    public void Merge_MarksNoAnswerAsNotAnswered_WithoutTrustingTheModel()
    {
        var turns = new List<InterviewQuestionReview.QuestionTurn>
        {
            new() { Index = 1, Question = "What is encapsulation?" }
        };
        var judgements = new List<QuestionJudgementResponse>
        {
            new() { Index = 1, Verdict = "Correct", Reason = "Good.", BetterAnswer = "" }
        };

        var reviews = InterviewQuestionReview.Merge(turns, judgements);

        Assert.Equal("Not answered", reviews[0].Verdict);
        Assert.Equal("No answer was given to this question.", reviews[0].Reason);
    }

    [Fact]
    public void Merge_MarksAMissingJudgementAsUnclear()
    {
        var turns = new List<InterviewQuestionReview.QuestionTurn>
        {
            new() { Index = 1, Question = "What is a primary key?", Answers = { "A unique row id." } }
        };

        var reviews = InterviewQuestionReview.Merge(turns, new List<QuestionJudgementResponse>());

        Assert.Equal("Unclear", reviews[0].Verdict);
        Assert.Equal("A unique row id.", reviews[0].LearnerAnswer);
    }

    [Theory]
    [InlineData("correct", "Correct")]
    [InlineData("Partly correct", "Partly correct")]
    [InlineData("partially correct", "Partly correct")]
    [InlineData("Incorrect", "Incorrect")]
    [InlineData("Not answered", "Not answered")]
    [InlineData("something else", "Unclear")]
    [InlineData(null, "Unclear")]
    public void NormalizeVerdict_MapsToTheFixedSet(string? input, string expected)
    {
        Assert.Equal(expected, InterviewQuestionReview.NormalizeVerdict(input));
    }

    private static ConversationMessage Msg(string senderType, string text, int secondsOffset) => new()
    {
        Id = Guid.NewGuid(),
        SenderType = senderType,
        Message = text,
        CreatedAt = new DateTime(2026, 11, 9, 8, 0, 0, DateTimeKind.Utc).AddSeconds(secondsOffset)
    };
}
