using WaiCoach.TeamsLiveMediaWorker.Services;

namespace WaiCoach.TeamsLiveMediaWorker.Tests;

public sealed class MeetingCheckInTests
{
    private static readonly DateTime ScheduledEnd = new(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc);

    private static MeetingCheckIn Create(int maxExtensions = 3)
        => new(ScheduledEnd, TimeSpan.FromMinutes(5), maxExtensions, TimeSpan.FromSeconds(45));

    [Fact]
    public void BeforeScheduledEnd_DoesNothing()
    {
        var checkIn = Create();

        Assert.Equal(CheckInAction.None, checkIn.Tick(ScheduledEnd.AddSeconds(-1)));
    }

    [Fact]
    public void AtScheduledEnd_AsksToContinue()
    {
        var checkIn = Create();

        Assert.Equal(CheckInAction.AskToContinue, checkIn.Tick(ScheduledEnd));
    }

    [Fact]
    public void WhileWaitingForAnswer_EndsOnlyAfterTimeout()
    {
        var checkIn = Create();
        checkIn.MarkAsked(ScheduledEnd);

        Assert.True(checkIn.IsAwaitingAnswer);
        Assert.Equal(CheckInAction.None, checkIn.Tick(ScheduledEnd.AddSeconds(30)));
        Assert.Equal(CheckInAction.EndNoAnswer, checkIn.Tick(ScheduledEnd.AddSeconds(45)));
    }

    [Fact]
    public void YesAnswer_AsksAgainFiveMinutesLater()
    {
        var checkIn = Create();
        checkIn.MarkAsked(ScheduledEnd);

        Assert.Equal(CheckInAnswer.Continue, checkIn.Answer("yes", ScheduledEnd));
        Assert.False(checkIn.IsAwaitingAnswer);
        Assert.Equal(1, checkIn.ExtensionsGranted);
        Assert.Equal(CheckInAction.None, checkIn.Tick(ScheduledEnd.AddMinutes(4).AddSeconds(59)));
        Assert.Equal(CheckInAction.AskToContinue, checkIn.Tick(ScheduledEnd.AddMinutes(5)));
    }

    [Fact]
    public void ExtensionLimitReached_EndsInsteadOfAskingAgain()
    {
        var checkIn = Create(maxExtensions: 1);
        checkIn.MarkAsked(ScheduledEnd);
        checkIn.Answer("yes", ScheduledEnd);

        Assert.Equal(CheckInAction.EndForTimeLimit, checkIn.Tick(ScheduledEnd.AddMinutes(5)));
    }

    [Fact]
    public void ZeroExtensions_EndsAtScheduledEnd()
    {
        var checkIn = Create(maxExtensions: 0);

        Assert.Equal(CheckInAction.EndForTimeLimit, checkIn.Tick(ScheduledEnd));
    }

    [Fact]
    public void TwoUnclearAnswers_EndTheSession()
    {
        var checkIn = Create();
        checkIn.MarkAsked(ScheduledEnd);

        Assert.Equal(CheckInAnswer.Unclear, checkIn.Answer("hmm", ScheduledEnd));
        checkIn.MarkAsked(ScheduledEnd);
        Assert.Equal(CheckInAnswer.End, checkIn.Answer("what", ScheduledEnd));
    }

    [Theory]
    [InlineData("yes")]
    [InlineData("Yes, continue.")]
    [InlineData("yeah sure")]
    [InlineData("okay, keep going")]
    [InlineData("of course")]
    public void AffirmativeReply_Continues(string text)
    {
        Assert.Equal(CheckInAnswer.Continue, MeetingCheckIn.ClassifyAnswer(text));
    }

    [Theory]
    [InlineData("no")]
    [InlineData("No thanks")]
    [InlineData("goodbye")]
    [InlineData("that's all for today")]
    [InlineData("not now")]
    [InlineData("I'm done")]
    public void NegativeReply_Ends(string text)
    {
        Assert.Equal(CheckInAnswer.End, MeetingCheckIn.ClassifyAnswer(text));
    }

    [Theory]
    [InlineData("I have a question about pricing")]
    [InlineData("")]
    [InlineData("   ")]
    public void OtherReply_IsUnclear(string text)
    {
        Assert.Equal(CheckInAnswer.Unclear, MeetingCheckIn.ClassifyAnswer(text));
    }

    [Fact]
    public void WordInsideAnotherWord_DoesNotCountAsNo()
    {
        // "not" must not match inside "notes", and "end" must not match inside "send".
        Assert.Equal(CheckInAnswer.Unclear, MeetingCheckIn.ClassifyAnswer("I will send you the notes"));
    }
}
