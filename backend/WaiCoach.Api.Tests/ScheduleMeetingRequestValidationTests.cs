using System.ComponentModel.DataAnnotations;
using WaiCoach.Api.DTOs;

namespace WaiCoach.Api.Tests;

/// <summary>
/// Requirement 4 calls for server-side validation, not just the React form. These tests exercise
/// the data annotations ASP.NET Core applies during model binding so a client that bypasses the
/// admin UI (or a stale frontend build) still gets rejected.
/// </summary>
public class ScheduleMeetingRequestValidationTests
{
    [Fact]
    public void Agenda_WithinLimit_IsValid()
    {
        var request = Valid();
        request.Agenda = new string('a', 4000);

        Assert.True(TryValidate(request, out _));
    }

    [Fact]
    public void Agenda_OverLimit_IsRejected()
    {
        var request = Valid();
        request.Agenda = new string('a', 4001);

        var isValid = TryValidate(request, out var results);

        Assert.False(isValid);
        Assert.Contains(results, r => r.MemberNames.Contains(nameof(ScheduleMeetingRequest.Agenda)));
    }

    [Fact]
    public void Agenda_Null_IsValid()
    {
        var request = Valid();
        request.Agenda = null;

        Assert.True(TryValidate(request, out _));
    }

    [Fact]
    public void Title_StillRequired_WhenAgendaProvided()
    {
        var request = Valid();
        request.Title = string.Empty;
        request.Agenda = "Discuss goals";

        var isValid = TryValidate(request, out var results);

        Assert.False(isValid);
        Assert.Contains(results, r => r.MemberNames.Contains(nameof(ScheduleMeetingRequest.Title)));
    }

    private static ScheduleMeetingRequest Valid() => new()
    {
        Title = "Kickoff coaching",
        ScheduledAt = DateTime.UtcNow.AddHours(1),
        ScenarioId = Guid.NewGuid(),
        UserId = Guid.NewGuid()
    };

    private static bool TryValidate(ScheduleMeetingRequest request, out List<ValidationResult> results)
    {
        results = new List<ValidationResult>();
        var context = new ValidationContext(request);
        return Validator.TryValidateObject(request, context, results, validateAllProperties: true);
    }
}
