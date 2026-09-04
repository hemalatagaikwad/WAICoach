using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WaiCoach.Api.Data;
using WaiCoach.Api.Services;

namespace WaiCoach.Api.Controllers.Admin;

[ApiController]
[Route("api/admin/exports")]
public class AdminExportsController : ControllerBase
{
    private readonly WaiCoachDbContext _db;

    public AdminExportsController(WaiCoachDbContext db)
    {
        _db = db;
    }

    [HttpGet("sessions")]
    public async Task<IActionResult> ExportSessions(
        [FromQuery] string? role,
        [FromQuery] Guid? scenarioId,
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        [FromQuery] string format = "csv",
        CancellationToken cancellationToken = default)
    {
        if (!string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new { message = "Only format=csv is supported." });
        }

        var sessions = await AdminQueryHelper
            .FilterSessions(_db, role, scenarioId, from, to)
            .OrderByDescending(s => s.StartedAt)
            .ToListAsync(cancellationToken);

        var sb = new StringBuilder();
        sb.AppendLine("SessionId,Participant,Role,Scenario,StartedAt,EndedAt,DurationMinutes,Status,Score,Sentiment");

        foreach (var item in sessions.Select(AdminQueryHelper.ToAdminSessionListItem))
        {
            sb.AppendLine(string.Join(",",
                Csv(item.SessionId.ToString()),
                Csv(item.ParticipantName),
                Csv(item.Role),
                Csv(item.ScenarioName),
                Csv(item.StartedAt.ToString("o", CultureInfo.InvariantCulture)),
                Csv(item.EndedAt?.ToString("o", CultureInfo.InvariantCulture) ?? ""),
                Csv(item.DurationMinutes?.ToString(CultureInfo.InvariantCulture) ?? ""),
                Csv(item.Status),
                Csv(item.OverallScore?.ToString(CultureInfo.InvariantCulture) ?? ""),
                Csv(item.CustomerSentiment ?? "")));
        }

        return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv", "sessions-export.csv");
    }

    [HttpGet("participants")]
    public async Task<IActionResult> ExportParticipants(
        [FromQuery] string? role,
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        [FromQuery] string format = "csv",
        CancellationToken cancellationToken = default)
    {
        if (!string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new { message = "Only format=csv is supported." });
        }

        var usersQuery = _db.Users.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(role))
        {
            usersQuery = usersQuery.Where(u => u.Role == role);
        }

        var users = await usersQuery.OrderBy(u => u.Name).ToListAsync(cancellationToken);
        var userIds = users.Select(u => u.Id).ToList();
        var sessions = await _db.PracticeSessions.AsNoTracking()
            .Include(s => s.Feedback)
            .Where(s => userIds.Contains(s.UserId))
            .ToListAsync(cancellationToken);

        if (from.HasValue)
        {
            sessions = sessions.Where(s => s.StartedAt >= from.Value).ToList();
        }

        if (to.HasValue)
        {
            var end = to.Value.Date.AddDays(1);
            sessions = sessions.Where(s => s.StartedAt < end).ToList();
        }

        var enrollments = await _db.Enrollments.AsNoTracking()
            .Where(e => userIds.Contains(e.UserId))
            .ToListAsync(cancellationToken);

        var sb = new StringBuilder();
        sb.AppendLine("Id,Name,Email,Role,Team,EnrollmentStatus,SessionsCompleted,AverageScore,LastSessionAt,Status");

        foreach (var user in users)
        {
            var dto = AdminQueryHelper.ToParticipantListItem(
                user,
                sessions.Where(s => s.UserId == user.Id),
                enrollments.Where(e => e.UserId == user.Id));

            sb.AppendLine(string.Join(",",
                Csv(dto.Id.ToString()),
                Csv(dto.Name),
                Csv(dto.Email),
                Csv(dto.Role),
                Csv(dto.Team),
                Csv(dto.EnrollmentStatus),
                Csv(dto.SessionsCompleted.ToString(CultureInfo.InvariantCulture)),
                Csv(dto.AverageScore?.ToString(CultureInfo.InvariantCulture) ?? ""),
                Csv(dto.LastSessionAt?.ToString("o", CultureInfo.InvariantCulture) ?? ""),
                Csv(dto.Status)));
        }

        return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv", "participants-export.csv");
    }

    [HttpGet("scenario-usage")]
    public async Task<IActionResult> ExportScenarioUsage(
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        [FromQuery] string format = "csv",
        CancellationToken cancellationToken = default)
    {
        if (!string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new { message = "Only format=csv is supported." });
        }

        var sessions = await AdminQueryHelper
            .FilterSessions(_db, null, null, from, to)
            .ToListAsync(cancellationToken);

        var rows = sessions
            .GroupBy(s => new { s.ScenarioId, s.Scenario.Name })
            .Select(g => new
            {
                g.Key.ScenarioId,
                g.Key.Name,
                SessionCount = g.Count(),
                CompletedCount = g.Count(s => s.Status == "Completed"),
                AverageScore = g.Where(s => s.Feedback != null).Select(s => (double?)s.Feedback!.OverallScore).DefaultIfEmpty().Average()
            })
            .OrderByDescending(x => x.SessionCount)
            .ToList();

        var sb = new StringBuilder();
        sb.AppendLine("ScenarioId,ScenarioName,SessionCount,CompletedCount,AverageScore");
        foreach (var row in rows)
        {
            sb.AppendLine(string.Join(",",
                Csv(row.ScenarioId.ToString()),
                Csv(row.Name),
                Csv(row.SessionCount.ToString(CultureInfo.InvariantCulture)),
                Csv(row.CompletedCount.ToString(CultureInfo.InvariantCulture)),
                Csv(row.AverageScore?.ToString("0.0", CultureInfo.InvariantCulture) ?? "")));
        }

        return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv", "scenario-usage-export.csv");
    }

    private static string Csv(string value)
    {
        if (value.Contains('"') || value.Contains(',') || value.Contains('\n'))
        {
            return $"\"{value.Replace("\"", "\"\"")}\"";
        }

        return value;
    }
}
