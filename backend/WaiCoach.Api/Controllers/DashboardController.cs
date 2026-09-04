using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WaiCoach.Api.Data;
using WaiCoach.Api.DTOs;
using WaiCoach.Api.Services;

namespace WaiCoach.Api.Controllers;

[ApiController]
[Route("api/dashboard")]
public class DashboardController : ControllerBase
{
    private readonly WaiCoachDbContext _db;

    public DashboardController(WaiCoachDbContext db)
    {
        _db = db;
    }

    [HttpGet("stats")]
    public async Task<ActionResult<DashboardStatsDto>> GetStats(
        [FromQuery] Guid? userId,
        CancellationToken cancellationToken)
    {
        var id = RequestUser.Resolve(Request, userId);
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, cancellationToken);
        if (user is null)
        {
            return NotFound(new { message = "User not found." });
        }

        var sessions = await _db.PracticeSessions
            .AsNoTracking()
            .Where(s => s.UserId == id)
            .Select(s => new { s.Status, Score = s.Feedback != null ? (int?)s.Feedback.OverallScore : null })
            .ToListAsync(cancellationToken);

        var completed = sessions.Where(s => s.Status == "Completed").ToList();
        var scores = completed.Where(s => s.Score.HasValue).Select(s => s.Score!.Value).ToList();

        return Ok(new DashboardStatsDto
        {
            UserName = user.Name,
            TotalSessions = sessions.Count,
            CompletedSessions = completed.Count,
            AverageScore = scores.Count == 0 ? null : Math.Round(scores.Average(), 1)
        });
    }
}
