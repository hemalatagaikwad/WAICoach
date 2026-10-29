using WaiCoach.Api.Entities;
using WaiCoach.Api.Services;

namespace WaiCoach.Api.Tests;

public sealed class MeetingRescheduleRulesTests
{
    private static readonly DateTime Now = new(2026, 10, 29, 6, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void ScheduledMeeting_CanMoveToAFutureTime()
    {
        var meeting = EligibleMeeting();

        Assert.Null(MeetingRescheduleRules.BlockReason(
            meeting,
            Now.AddHours(2),
            Now));
    }

    [Theory]
    [InlineData("Completed")]
    [InlineData("Cancelled")]
    [InlineData("Canceled")]
    [InlineData("InProgress")]
    public void ClosedOrStartedMeeting_CannotBeEdited(string status)
    {
        var meeting = EligibleMeeting();
        meeting.Status = status;

        Assert.NotNull(MeetingRescheduleRules.BlockReason(meeting, Now.AddHours(2), Now));
    }

    [Fact]
    public void PastTime_IsRejected()
    {
        var meeting = EligibleMeeting();

        Assert.Equal(
            "Choose a future date and time.",
            MeetingRescheduleRules.BlockReason(meeting, Now.AddMinutes(-1), Now));
    }

    [Fact]
    public void GraphClock_FormatsUtcWithoutTrailingZ()
    {
        var formatted = GraphCalendarClock.FormatUtc(new DateTime(2026, 10, 29, 7, 14, 0, DateTimeKind.Utc));

        Assert.Equal("2026-10-29T07:14:00", formatted);
        Assert.DoesNotContain("Z", formatted, StringComparison.OrdinalIgnoreCase);
    }

    private static MeetingSchedule EligibleMeeting() => new()
    {
        Id = Guid.NewGuid(),
        Status = "Scheduled",
        Title = "Coaching"
    };
}
