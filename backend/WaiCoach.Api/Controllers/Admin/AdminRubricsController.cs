using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WaiCoach.Api.Data;
using WaiCoach.Api.DTOs.Admin;
using WaiCoach.Api.Entities;

namespace WaiCoach.Api.Controllers.Admin;

[ApiController]
[Route("api/admin/rubrics")]
public class AdminRubricsController : ControllerBase
{
    private readonly WaiCoachDbContext _db;

    public AdminRubricsController(WaiCoachDbContext db) => _db = db;

    [HttpGet]
    public async Task<ActionResult<List<RubricDto>>> List(
        [FromQuery] Guid? roleId,
        [FromQuery] bool? activeOnly,
        [FromQuery] string? search,
        CancellationToken cancellationToken)
    {
        var query = _db.Rubrics.AsNoTracking().Include(r => r.Role).AsQueryable();
        if (roleId.HasValue) query = query.Where(r => r.RoleId == roleId);
        if (activeOnly == true) query = query.Where(r => r.IsActive);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(r => r.Name.ToLower().Contains(term));
        }

        var items = await query.OrderBy(r => r.Name).ToListAsync(cancellationToken);
        return Ok(items.Select(Map).ToList());
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<RubricDto>> Get(Guid id, CancellationToken cancellationToken)
    {
        var rubric = await _db.Rubrics.AsNoTracking()
            .Include(r => r.Role)
            .FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        return rubric is null ? NotFound(new { message = "Rubric not found." }) : Ok(Map(rubric));
    }

    [HttpPost]
    public async Task<ActionResult<RubricDto>> Create(
        [FromBody] UpsertRubricRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var rules = CleanRules(request.Rules);
        if (rules.Count == 0)
        {
            return BadRequest(new { message = "At least one Golden Rule is required." });
        }

        if (request.RoleId.HasValue
            && !await _db.Roles.AnyAsync(r => r.Id == request.RoleId && r.IsActive, cancellationToken))
        {
            return BadRequest(new { message = "Role not found or inactive." });
        }

        var rubric = new Rubric
        {
            Id = Guid.NewGuid(),
            Name = request.Name.Trim(),
            Description = request.Description?.Trim() ?? string.Empty,
            RulesJson = JsonSerializer.Serialize(rules),
            RoleId = request.RoleId,
            IsActive = request.IsActive
        };
        _db.Rubrics.Add(rubric);
        await _db.SaveChangesAsync(cancellationToken);
        await _db.Entry(rubric).Reference(r => r.Role).LoadAsync(cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = rubric.Id }, Map(rubric));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<RubricDto>> Update(
        Guid id,
        [FromBody] UpsertRubricRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var rubric = await _db.Rubrics.Include(r => r.Role)
            .FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (rubric is null) return NotFound(new { message = "Rubric not found." });

        var rules = CleanRules(request.Rules);
        if (rules.Count == 0)
        {
            return BadRequest(new { message = "At least one Golden Rule is required." });
        }

        if (request.RoleId.HasValue
            && !await _db.Roles.AnyAsync(r => r.Id == request.RoleId, cancellationToken))
        {
            return BadRequest(new { message = "Role not found." });
        }

        rubric.Name = request.Name.Trim();
        rubric.Description = request.Description?.Trim() ?? string.Empty;
        rubric.RulesJson = JsonSerializer.Serialize(rules);
        rubric.RoleId = request.RoleId;
        rubric.IsActive = request.IsActive;
        await _db.SaveChangesAsync(cancellationToken);
        await _db.Entry(rubric).Reference(r => r.Role).LoadAsync(cancellationToken);
        return Ok(Map(rubric));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var rubric = await _db.Rubrics.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (rubric is null) return NotFound(new { message = "Rubric not found." });

        var inUse = await _db.Scenarios.AnyAsync(s => s.RubricId == id, cancellationToken);
        if (inUse)
        {
            rubric.IsActive = false;
            await _db.SaveChangesAsync(cancellationToken);
            return Ok(new { message = "Rubric is linked to scenarios, so it was deactivated.", softDeleted = true });
        }

        _db.Rubrics.Remove(rubric);
        await _db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    private static List<string> CleanRules(IEnumerable<string> rules)
        => rules.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r.Trim()).ToList();

    private static RubricDto Map(Rubric r)
    {
        var rules = JsonSerializer.Deserialize<List<string>>(r.RulesJson) ?? new List<string>();
        return new RubricDto
        {
            Id = r.Id,
            Name = r.Name,
            Description = r.Description,
            Rules = rules,
            RoleId = r.RoleId,
            RoleName = r.Role?.Name,
            IsActive = r.IsActive
        };
    }
}
