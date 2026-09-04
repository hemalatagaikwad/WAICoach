using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using WaiCoach.Api.Data;
using WaiCoach.Api.DTOs;
using WaiCoach.Api.Options;
using WaiCoach.Api.Services;

namespace WaiCoach.Api.Controllers;

[ApiController]
[Route("api/users")]
public class UsersController : ControllerBase
{
    private readonly WaiCoachDbContext _db;
    private readonly AppOptions _appOptions;

    public UsersController(WaiCoachDbContext db, IOptions<AppOptions> appOptions)
    {
        _db = db;
        _appOptions = appOptions.Value;
    }

    [HttpGet]
    public async Task<ActionResult<List<CurrentUserDto>>> List(CancellationToken cancellationToken)
    {
        var users = await _db.Users
            .AsNoTracking()
            .Where(u => u.Status == "Active")
            .OrderBy(u => u.Name)
            .Select(u => new CurrentUserDto
            {
                Id = u.Id,
                Name = u.Name,
                Email = u.Email,
                Role = u.Role
            })
            .ToListAsync(cancellationToken);

        return Ok(users);
    }

    [HttpGet("me")]
    public async Task<ActionResult<CurrentUserDto>> GetMe(
        [FromQuery] Guid? userId,
        CancellationToken cancellationToken)
    {
        var id = RequestUser.Resolve(Request, userId);
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, cancellationToken);
        if (user is null)
        {
            return NotFound(new { message = "User not found." });
        }

        return Ok(new CurrentUserDto
        {
            Id = user.Id,
            Name = user.Name,
            Email = user.Email,
            Role = user.Role
        });
    }

    [HttpGet("me/meetings")]
    public async Task<ActionResult<List<MeetingScheduleDto>>> GetMyMeetings(
        [FromQuery] Guid? userId,
        CancellationToken cancellationToken)
    {
        var id = RequestUser.Resolve(Request, userId);

        var meetings = await _db.MeetingSchedules
            .AsNoTracking()
            .Include(x => x.Scenario)
            .Include(x => x.User)
            .Include(x => x.PracticeSession)
                .ThenInclude(s => s!.Feedback)
            .Where(x => x.UserId == id)
            .OrderByDescending(x => x.ScheduledAt)
            .ToListAsync(cancellationToken);

        return Ok(meetings.Select(schedule =>
        {
            var sessionCompleted = schedule.PracticeSession is not null
                && string.Equals(schedule.PracticeSession.Status, "Completed", StringComparison.OrdinalIgnoreCase);
            return new MeetingScheduleDto
            {
                Id = schedule.Id,
                Title = schedule.Title,
                ScheduledAt = schedule.ScheduledAt,
                ScenarioId = schedule.ScenarioId,
                ScenarioName = schedule.Scenario?.Name ?? string.Empty,
                UserId = schedule.UserId,
                UserName = schedule.User?.Name ?? string.Empty,
                AttendeeEmail = schedule.AttendeeEmail,
                Status = sessionCompleted ? "Completed" : schedule.Status,
                SessionId = schedule.SessionId,
                HasFeedback = schedule.PracticeSession?.Feedback is not null,
                CalendarEventId = schedule.CalendarEventId,
                JoinUrl = schedule.JoinUrl,
                AppJoinUrl = _appOptions.BuildMeetingJoinUrl(schedule.Id),
                CreatedAt = schedule.CreatedAt,
            };
        }).ToList());
    }
}
