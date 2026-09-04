using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WaiCoach.Api.Data;
using WaiCoach.Api.DTOs.Admin;
using WaiCoach.Api.Services;

namespace WaiCoach.Api.Controllers.Admin;

[ApiController]
[Route("api/admin/dashboard")]
public class AdminDashboardController : ControllerBase
{
    private readonly WaiCoachDbContext _db;

    public AdminDashboardController(WaiCoachDbContext db)
    {
        _db = db;
    }

    /// <summary>Org-wide L&amp;D dashboard summary for the Admin UI.</summary>
    [HttpGet("summary")]
    [ProducesResponseType(typeof(AdminDashboardSummaryDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AdminDashboardSummaryDto>> GetSummary(
        [FromQuery] string? role,
        [FromQuery] Guid? scenarioId,
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        CancellationToken cancellationToken)
    {
        var usersQuery = _db.Users.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(role))
        {
            usersQuery = usersQuery.Where(u => u.Role == role);
        }

        var users = await usersQuery.ToListAsync(cancellationToken);
        var sessions = await AdminQueryHelper
            .FilterSessions(_db, role, scenarioId, from, to)
            .ToListAsync(cancellationToken);

        var completed = sessions.Where(s => s.Status == "Completed").ToList();
        var scores = completed
            .Where(s => s.Feedback != null)
            .Select(s => s.Feedback!.OverallScore)
            .ToList();

        var activeParticipantIds = sessions
            .Where(s => s.Status == "InProgress"
                        || s.StartedAt >= DateTime.UtcNow.AddDays(-30))
            .Select(s => s.UserId)
            .Distinct()
            .ToHashSet();

        var roleProgress = users
            .GroupBy(u => u.Role)
            .Select(g =>
            {
                var roleSessions = sessions.Where(s => s.User.Role == g.Key).ToList();
                var roleCompleted = roleSessions.Where(s => s.Status == "Completed").ToList();
                var roleScores = roleCompleted
                    .Where(s => s.Feedback != null)
                    .Select(s => s.Feedback!.OverallScore)
                    .ToList();

                return new RoleProgressDto
                {
                    Role = g.Key,
                    Participants = g.Count(),
                    CompletedSessions = roleCompleted.Count,
                    AverageScore = roleScores.Count == 0 ? null : Math.Round(roleScores.Average(), 1)
                };
            })
            .OrderBy(r => r.Role)
            .ToList();

        var recent = sessions
            .OrderByDescending(s => s.StartedAt)
            .Take(10)
            .Select(AdminQueryHelper.ToAdminSessionListItem)
            .Select(s => new RecentSessionDto
            {
                SessionId = s.SessionId,
                ParticipantName = s.ParticipantName,
                Role = s.Role,
                ScenarioName = s.ScenarioName,
                StartedAt = s.StartedAt,
                Status = s.Status,
                OverallScore = s.OverallScore
            })
            .ToList();

        var dto = new AdminDashboardSummaryDto
        {
            TotalParticipants = users.Count,
            ActiveParticipants = users.Count(u => activeParticipantIds.Contains(u.Id) || u.Status == "Active"),
            SessionsCompleted = completed.Count,
            AverageScore = scores.Count == 0 ? null : Math.Round(scores.Average(), 1),
            CompletionRate = sessions.Count == 0
                ? 0
                : Math.Round(completed.Count * 100.0 / sessions.Count, 1),
            RoleProgress = roleProgress,
            RecentSessions = recent,
            ScoreTrend = AdminQueryHelper.BuildDailyTrend(sessions)
        };

        // Prefer counting Active status for ActiveParticipants when no session activity filter applied.
        if (!from.HasValue && !to.HasValue && !scenarioId.HasValue)
        {
            dto.ActiveParticipants = users.Count(u => u.Status == "Active");
        }

        return Ok(dto);
    }
}
