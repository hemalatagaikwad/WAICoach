using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WaiCoach.Api.Data;
using WaiCoach.Api.DTOs.Admin;
using WaiCoach.Api.Entities;
using WaiCoach.Api.Services;

namespace WaiCoach.Api.Controllers.Admin;

[ApiController]
[Route("api/admin/participants")]
public class AdminParticipantsController : ControllerBase
{
    private readonly WaiCoachDbContext _db;

    public AdminParticipantsController(WaiCoachDbContext db)
    {
        _db = db;
    }

    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<ParticipantListItemDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<ParticipantListItemDto>>> List(
        [FromQuery] string? search,
        [FromQuery] string? role,
        [FromQuery] string? team,
        [FromQuery] string? status,
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        CancellationToken cancellationToken = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = _db.Users.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(u =>
                u.Name.ToLower().Contains(term) || u.Email.ToLower().Contains(term));
        }

        if (!string.IsNullOrWhiteSpace(role))
        {
            query = query.Where(u => u.Role == role);
        }

        if (!string.IsNullOrWhiteSpace(team))
        {
            query = query.Where(u => u.Team == team);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(u => u.Status == status);
        }

        var total = await query.CountAsync(cancellationToken);
        var users = await query
            .OrderBy(u => u.Name)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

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

        var items = users
            .Select(u => AdminQueryHelper.ToParticipantListItem(
                u,
                sessions.Where(s => s.UserId == u.Id),
                enrollments.Where(e => e.UserId == u.Id)))
            .ToList();

        return Ok(new PagedResult<ParticipantListItemDto>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = total
        });
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ParticipantDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ParticipantDetailDto>> Get(Guid id, CancellationToken cancellationToken)
    {
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, cancellationToken);
        if (user is null)
        {
            return NotFound(new { message = "Participant not found." });
        }

        var sessions = await _db.PracticeSessions.AsNoTracking()
            .Include(s => s.Scenario)
            .Include(s => s.Feedback)
            .Where(s => s.UserId == id)
            .OrderByDescending(s => s.StartedAt)
            .ToListAsync(cancellationToken);

        var enrollments = await _db.Enrollments.AsNoTracking()
            .Include(e => e.Scenario)
            .Include(e => e.User)
            .Where(e => e.UserId == id)
            .ToListAsync(cancellationToken);

        var summary = AdminQueryHelper.ToParticipantListItem(user, sessions, enrollments);

        return Ok(new ParticipantDetailDto
        {
            Id = summary.Id,
            Name = summary.Name,
            Email = summary.Email,
            Role = summary.Role,
            Team = summary.Team,
            EnrollmentStatus = summary.EnrollmentStatus,
            SessionsCompleted = summary.SessionsCompleted,
            AverageScore = summary.AverageScore,
            LastSessionAt = summary.LastSessionAt,
            Status = summary.Status,
            Sessions = sessions.Select(s => new ParticipantSessionSummaryDto
            {
                SessionId = s.Id,
                ScenarioId = s.ScenarioId,
                ScenarioName = s.Scenario?.Name ?? string.Empty,
                StartedAt = s.StartedAt,
                EndedAt = s.EndedAt,
                Status = s.Status,
                OverallScore = s.Feedback?.OverallScore,
                CustomerSentiment = s.Feedback?.CustomerSentiment
            }).ToList(),
            Enrollments = enrollments.Select(MapEnrollment).ToList()
        });
    }

    [HttpPost]
    [ProducesResponseType(typeof(ParticipantListItemDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<ParticipantListItemDto>> Create(
        [FromBody] UpsertParticipantRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var email = request.Email.Trim().ToLowerInvariant();
        if (await _db.Users.AnyAsync(u => u.Email.ToLower() == email, cancellationToken))
        {
            return Conflict(new { message = "A participant with this email already exists." });
        }

        var user = new User
        {
            Id = Guid.NewGuid(),
            Name = request.Name.Trim(),
            Email = request.Email.Trim(),
            Role = request.Role.Trim(),
            Team = request.Team?.Trim() ?? string.Empty,
            Status = string.IsNullOrWhiteSpace(request.Status) ? "Active" : request.Status.Trim()
        };

        _db.Users.Add(user);
        await _db.SaveChangesAsync(cancellationToken);

        var dto = AdminQueryHelper.ToParticipantListItem(user, Array.Empty<PracticeSession>(), Array.Empty<Enrollment>());
        return CreatedAtAction(nameof(Get), new { id = user.Id }, dto);
    }

    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(ParticipantListItemDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ParticipantListItemDto>> Update(
        Guid id,
        [FromBody] UpsertParticipantRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == id, cancellationToken);
        if (user is null)
        {
            return NotFound(new { message = "Participant not found." });
        }

        var email = request.Email.Trim().ToLowerInvariant();
        if (await _db.Users.AnyAsync(u => u.Id != id && u.Email.ToLower() == email, cancellationToken))
        {
            return Conflict(new { message = "A participant with this email already exists." });
        }

        user.Name = request.Name.Trim();
        user.Email = request.Email.Trim();
        user.Role = request.Role.Trim();
        user.Team = request.Team?.Trim() ?? string.Empty;
        user.Status = string.IsNullOrWhiteSpace(request.Status) ? user.Status : request.Status.Trim();

        await _db.SaveChangesAsync(cancellationToken);

        var sessions = await _db.PracticeSessions.AsNoTracking()
            .Include(s => s.Feedback)
            .Where(s => s.UserId == id)
            .ToListAsync(cancellationToken);
        var enrollments = await _db.Enrollments.AsNoTracking()
            .Where(e => e.UserId == id)
            .ToListAsync(cancellationToken);

        return Ok(AdminQueryHelper.ToParticipantListItem(user, sessions, enrollments));
    }

    [HttpPost("bulk")]
    [ProducesResponseType(typeof(List<ParticipantListItemDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<List<ParticipantListItemDto>>> BulkCreate(
        [FromBody] BulkParticipantsRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var created = new List<User>();
        foreach (var item in request.Participants)
        {
            var email = item.Email.Trim().ToLowerInvariant();
            if (await _db.Users.AnyAsync(u => u.Email.ToLower() == email, cancellationToken))
            {
                continue;
            }

            var user = new User
            {
                Id = Guid.NewGuid(),
                Name = item.Name.Trim(),
                Email = item.Email.Trim(),
                Role = item.Role.Trim(),
                Team = item.Team?.Trim() ?? string.Empty,
                Status = string.IsNullOrWhiteSpace(item.Status) ? "Active" : item.Status.Trim()
            };
            _db.Users.Add(user);
            created.Add(user);
        }

        await _db.SaveChangesAsync(cancellationToken);

        return Ok(created
            .Select(u => AdminQueryHelper.ToParticipantListItem(u, Array.Empty<PracticeSession>(), Array.Empty<Enrollment>()))
            .ToList());
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == id, cancellationToken);
        if (user is null)
        {
            return NotFound(new { message = "Participant not found." });
        }

        var hasSessions = await _db.PracticeSessions.AnyAsync(s => s.UserId == id, cancellationToken);
        if (hasSessions)
        {
            user.Status = "Inactive";
            await _db.SaveChangesAsync(cancellationToken);
            return Ok(new
            {
                message = "Participant has sessions, so they were deactivated (soft delete).",
                softDeleted = true
            });
        }

        var enrollments = await _db.Enrollments.Where(e => e.UserId == id).ToListAsync(cancellationToken);
        _db.Enrollments.RemoveRange(enrollments);
        _db.Users.Remove(user);
        await _db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    private static EnrollmentDto MapEnrollment(Enrollment e) => new()
    {
        Id = e.Id,
        ParticipantId = e.UserId,
        ParticipantName = e.User?.Name ?? string.Empty,
        ScenarioId = e.ScenarioId,
        ScenarioName = e.Scenario?.Name ?? string.Empty,
        Status = e.Status,
        EnrolledAt = e.EnrolledAt
    };
}
