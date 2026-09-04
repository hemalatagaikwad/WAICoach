using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WaiCoach.Api.Data;
using WaiCoach.Api.DTOs.Admin;
using WaiCoach.Api.Entities;

namespace WaiCoach.Api.Controllers.Admin;

[ApiController]
[Route("api/admin/roles")]
public class AdminRolesController : ControllerBase
{
    private readonly WaiCoachDbContext _db;

    public AdminRolesController(WaiCoachDbContext db) => _db = db;

    [HttpGet]
    public async Task<ActionResult<List<RoleDto>>> List(
        [FromQuery] bool? activeOnly,
        CancellationToken cancellationToken)
    {
        var query = _db.Roles.AsNoTracking().AsQueryable();
        if (activeOnly == true)
        {
            query = query.Where(r => r.IsActive);
        }

        var items = await query.OrderBy(r => r.Name).ToListAsync(cancellationToken);
        return Ok(items.Select(Map).ToList());
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<RoleDto>> Get(Guid id, CancellationToken cancellationToken)
    {
        var role = await _db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        return role is null ? NotFound(new { message = "Role not found." }) : Ok(Map(role));
    }

    [HttpPost]
    public async Task<ActionResult<RoleDto>> Create(
        [FromBody] UpsertRoleRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var name = request.Name.Trim();
        if (await _db.Roles.AnyAsync(r => r.Name == name, cancellationToken))
        {
            return Conflict(new { message = "A role with this name already exists." });
        }

        var role = new RoleMaster
        {
            Id = Guid.NewGuid(),
            Name = name,
            Description = request.Description?.Trim() ?? string.Empty,
            IsActive = request.IsActive
        };
        _db.Roles.Add(role);
        await _db.SaveChangesAsync(cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = role.Id }, Map(role));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<RoleDto>> Update(
        Guid id,
        [FromBody] UpsertRoleRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var role = await _db.Roles.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (role is null) return NotFound(new { message = "Role not found." });

        var name = request.Name.Trim();
        if (await _db.Roles.AnyAsync(r => r.Id != id && r.Name == name, cancellationToken))
        {
            return Conflict(new { message = "A role with this name already exists." });
        }

        role.Name = name;
        role.Description = request.Description?.Trim() ?? string.Empty;
        role.IsActive = request.IsActive;
        await _db.SaveChangesAsync(cancellationToken);
        return Ok(Map(role));
    }

    /// <summary>Soft-delete when referenced; hard-delete only when unused.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var role = await _db.Roles.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (role is null) return NotFound(new { message = "Role not found." });

        var inUse =
            await _db.Personas.AnyAsync(p => p.RoleId == id, cancellationToken)
            || await _db.Rubrics.AnyAsync(r => r.RoleId == id, cancellationToken)
            || await _db.Users.AnyAsync(u => u.Role == role.Name, cancellationToken)
            || await _db.Scenarios.AnyAsync(s => s.Role == role.Name, cancellationToken);

        if (inUse)
        {
            role.IsActive = false;
            await _db.SaveChangesAsync(cancellationToken);
            return Ok(new { message = "Role is in use, so it was deactivated (soft delete).", softDeleted = true });
        }

        _db.Roles.Remove(role);
        await _db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    private static RoleDto Map(RoleMaster r) => new()
    {
        Id = r.Id,
        Name = r.Name,
        Description = r.Description,
        IsActive = r.IsActive
    };
}
