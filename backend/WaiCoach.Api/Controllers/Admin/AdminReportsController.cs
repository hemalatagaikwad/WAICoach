using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WaiCoach.Api.Data;
using WaiCoach.Api.DTOs.Admin;
using WaiCoach.Api.Services;

namespace WaiCoach.Api.Controllers.Admin;

[ApiController]
[Route("api/admin/reports")]
public class AdminReportsController : ControllerBase
{
    private readonly WaiCoachDbContext _db;

    public AdminReportsController(WaiCoachDbContext db)
    {
        _db = db;
    }

    [HttpGet("summary")]
    [ProducesResponseType(typeof(AdminReportSummaryDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AdminReportSummaryDto>> GetSummary(
        [FromQuery] string? role,
        [FromQuery] Guid? scenarioId,
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        CancellationToken cancellationToken)
    {
        var sessions = await AdminQueryHelper
            .FilterSessions(_db, role, scenarioId, from, to)
            .ToListAsync(cancellationToken);

        var usersQuery = _db.Users.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(role))
        {
            usersQuery = usersQuery.Where(u => u.Role == role);
        }

        var users = await usersQuery.ToListAsync(cancellationToken);
        var trend = AdminQueryHelper.BuildDailyTrend(sessions);

        var scenarioUsage = sessions
            .GroupBy(s => new { s.ScenarioId, Name = s.Scenario.Name })
            .Select(g =>
            {
                var completed = g.Where(s => s.Status == "Completed").ToList();
                var scores = completed
                    .Where(s => s.Feedback != null)
                    .Select(s => s.Feedback!.OverallScore)
                    .ToList();

                return new ScenarioUsageDto
                {
                    ScenarioId = g.Key.ScenarioId,
                    ScenarioName = g.Key.Name,
                    SessionCount = g.Count(),
                    CompletedCount = completed.Count,
                    AverageScore = scores.Count == 0 ? null : Math.Round(scores.Average(), 1)
                };
            })
            .OrderByDescending(x => x.SessionCount)
            .ToList();

        var rolePerformance = users
            .GroupBy(u => u.Role)
            .Select(g =>
            {
                var roleSessions = sessions.Where(s => s.User.Role == g.Key).ToList();
                var completed = roleSessions.Where(s => s.Status == "Completed").ToList();
                var scores = completed
                    .Where(s => s.Feedback != null)
                    .Select(s => s.Feedback!.OverallScore)
                    .ToList();

                return new RoleProgressDto
                {
                    Role = g.Key,
                    Participants = g.Count(),
                    CompletedSessions = completed.Count,
                    AverageScore = scores.Count == 0 ? null : Math.Round(scores.Average(), 1)
                };
            })
            .OrderBy(r => r.Role)
            .ToList();

        return Ok(new AdminReportSummaryDto
        {
            ScoreTrend = trend,
            CompletionTrend = trend,
            ScenarioUsage = scenarioUsage,
            RolePerformance = rolePerformance
        });
    }
}
