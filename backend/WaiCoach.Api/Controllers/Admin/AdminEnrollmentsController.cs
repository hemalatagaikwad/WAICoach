using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WaiCoach.Api.Data;
using WaiCoach.Api.DTOs.Admin;
using WaiCoach.Api.Entities;

namespace WaiCoach.Api.Controllers.Admin;

[ApiController]
[Route("api/admin/enrollments")]
public class AdminEnrollmentsController : ControllerBase
{
    private readonly WaiCoachDbContext _db;

    public AdminEnrollmentsController(WaiCoachDbContext db)
    {
        _db = db;
    }

    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<EnrollmentDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<EnrollmentDto>>> List(
        [FromQuery] Guid? participantId,
        [FromQuery] Guid? scenarioId,
        [FromQuery] string? status,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        CancellationToken cancellationToken = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = _db.Enrollments.AsNoTracking()
            .Include(e => e.User)
            .Include(e => e.Scenario)
            .AsQueryable();

        if (participantId.HasValue)
        {
            query = query.Where(e => e.UserId == participantId.Value);
        }

        if (scenarioId.HasValue)
        {
            query = query.Where(e => e.ScenarioId == scenarioId.Value);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(e => e.Status == status);
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(e => e.EnrolledAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return Ok(new PagedResult<EnrollmentDto>
        {
            Items = items.Select(Map).ToList(),
            Page = page,
            PageSize = pageSize,
            TotalCount = total
        });
    }

    [HttpPost]
    [ProducesResponseType(typeof(EnrollmentDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<EnrollmentDto>> Create(
        [FromBody] CreateEnrollmentRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var user = await _db.Users.FindAsync(new object[] { request.ParticipantId }, cancellationToken);
        if (user is null)
        {
            return NotFound(new { message = "Participant not found." });
        }

        var scenario = await _db.Scenarios.FindAsync(new object[] { request.ScenarioId }, cancellationToken);
        if (scenario is null)
        {
            return NotFound(new { message = "Scenario not found." });
        }

        var exists = await _db.Enrollments.AnyAsync(
            e => e.UserId == request.ParticipantId && e.ScenarioId == request.ScenarioId,
            cancellationToken);
        if (exists)
        {
            return Conflict(new { message = "Participant is already enrolled in this scenario." });
        }

        var enrollment = new Enrollment
        {
            Id = Guid.NewGuid(),
            UserId = request.ParticipantId,
            ScenarioId = request.ScenarioId,
            Status = "Enrolled",
            EnrolledAt = DateTime.UtcNow
        };

        _db.Enrollments.Add(enrollment);
        await _db.SaveChangesAsync(cancellationToken);

        enrollment.User = user;
        enrollment.Scenario = scenario;
        return CreatedAtAction(nameof(List), new { participantId = enrollment.UserId }, Map(enrollment));
    }

    [HttpPost("bulk")]
    [ProducesResponseType(typeof(List<EnrollmentDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<List<EnrollmentDto>>> BulkCreate(
        [FromBody] BulkEnrollmentRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var scenario = await _db.Scenarios.FindAsync(new object[] { request.ScenarioId }, cancellationToken);
        if (scenario is null)
        {
            return NotFound(new { message = "Scenario not found." });
        }

        var created = new List<Enrollment>();
        foreach (var participantId in request.ParticipantIds.Distinct())
        {
            var user = await _db.Users.FindAsync(new object[] { participantId }, cancellationToken);
            if (user is null)
            {
                continue;
            }

            var exists = await _db.Enrollments.AnyAsync(
                e => e.UserId == participantId && e.ScenarioId == request.ScenarioId,
                cancellationToken);
            if (exists)
            {
                continue;
            }

            var enrollment = new Enrollment
            {
                Id = Guid.NewGuid(),
                UserId = participantId,
                ScenarioId = request.ScenarioId,
                Status = "Enrolled",
                EnrolledAt = DateTime.UtcNow,
                User = user,
                Scenario = scenario
            };
            _db.Enrollments.Add(enrollment);
            created.Add(enrollment);
        }

        await _db.SaveChangesAsync(cancellationToken);
        return Ok(created.Select(Map).ToList());
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<EnrollmentDto>> Update(
        Guid id,
        [FromBody] UpdateEnrollmentRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var allowed = new[] { "Enrolled", "Completed", "Revoked" };
        if (!allowed.Contains(request.Status))
        {
            return BadRequest(new { message = "Status must be Enrolled, Completed, or Revoked." });
        }

        var enrollment = await _db.Enrollments
            .Include(e => e.User)
            .Include(e => e.Scenario)
            .FirstOrDefaultAsync(e => e.Id == id, cancellationToken);
        if (enrollment is null)
        {
            return NotFound(new { message = "Enrollment not found." });
        }

        enrollment.Status = request.Status.Trim();
        await _db.SaveChangesAsync(cancellationToken);
        return Ok(Map(enrollment));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var enrollment = await _db.Enrollments.FirstOrDefaultAsync(e => e.Id == id, cancellationToken);
        if (enrollment is null)
        {
            return NotFound(new { message = "Enrollment not found." });
        }

        _db.Enrollments.Remove(enrollment);
        await _db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    private static EnrollmentDto Map(Enrollment e) => new()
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
