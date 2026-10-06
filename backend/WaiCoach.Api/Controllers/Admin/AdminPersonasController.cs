using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WaiCoach.Api.Data;
using WaiCoach.Api.DTOs.Admin;
using WaiCoach.Api.Entities;
using WaiCoach.Api.Services;

namespace WaiCoach.Api.Controllers.Admin;

[ApiController]
[Route("api/admin/personas")]
public class AdminPersonasController : ControllerBase
{
    private readonly WaiCoachDbContext _db;

    public AdminPersonasController(WaiCoachDbContext db) => _db = db;

    [HttpGet]
    public async Task<ActionResult<List<PersonaDto>>> List(
        [FromQuery] Guid? roleId,
        [FromQuery] bool? activeOnly,
        [FromQuery] string? search,
        CancellationToken cancellationToken)
    {
        var query = _db.Personas.AsNoTracking().Include(p => p.Role).AsQueryable();
        if (roleId.HasValue) query = query.Where(p => p.RoleId == roleId);
        if (activeOnly == true) query = query.Where(p => p.IsActive);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(p =>
                p.Name.ToLower().Contains(term) || p.Title.ToLower().Contains(term));
        }

        var items = await query.OrderBy(p => p.Name).ToListAsync(cancellationToken);
        return Ok(items.Select(Map).ToList());
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<PersonaDto>> Get(Guid id, CancellationToken cancellationToken)
    {
        var persona = await _db.Personas.AsNoTracking()
            .Include(p => p.Role)
            .FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        return persona is null ? NotFound(new { message = "Persona not found." }) : Ok(Map(persona));
    }

    [HttpPost]
    public async Task<ActionResult<PersonaDto>> Create(
        [FromBody] UpsertPersonaRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        if (!CustomerVoiceCatalog.IsValidGender(request.Gender))
        {
            return BadRequest(new { message = "Gender must be Male, Female, or Neutral." });
        }

        if (request.RoleId.HasValue
            && !await _db.Roles.AnyAsync(r => r.Id == request.RoleId && r.IsActive, cancellationToken))
        {
            return BadRequest(new { message = "Role not found or inactive." });
        }

        var gender = CustomerVoiceCatalog.NormalizeGender(request.Gender);
        var persona = new Persona
        {
            Id = Guid.NewGuid(),
            Name = request.Name.Trim(),
            Title = request.Title.Trim(),
            Description = request.Description.Trim(),
            CommunicationStyle = request.CommunicationStyle?.Trim() ?? string.Empty,
            Gender = gender,
            VoiceName = string.IsNullOrWhiteSpace(request.VoiceName)
                ? CustomerVoiceCatalog.VoiceForGender(gender)
                : request.VoiceName.Trim(),
            RoleId = request.RoleId,
            IsActive = request.IsActive
        };
        _db.Personas.Add(persona);
        await _db.SaveChangesAsync(cancellationToken);

        await _db.Entry(persona).Reference(p => p.Role).LoadAsync(cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = persona.Id }, Map(persona));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<PersonaDto>> Update(
        Guid id,
        [FromBody] UpsertPersonaRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        if (!CustomerVoiceCatalog.IsValidGender(request.Gender))
        {
            return BadRequest(new { message = "Gender must be Male, Female, or Neutral." });
        }

        var persona = await _db.Personas.Include(p => p.Role)
            .FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (persona is null) return NotFound(new { message = "Persona not found." });

        if (request.RoleId.HasValue
            && !await _db.Roles.AnyAsync(r => r.Id == request.RoleId, cancellationToken))
        {
            return BadRequest(new { message = "Role not found." });
        }

        var gender = CustomerVoiceCatalog.NormalizeGender(request.Gender);
        persona.Name = request.Name.Trim();
        persona.Title = request.Title.Trim();
        persona.Description = request.Description.Trim();
        persona.CommunicationStyle = request.CommunicationStyle?.Trim() ?? string.Empty;
        persona.Gender = gender;
        persona.VoiceName = string.IsNullOrWhiteSpace(request.VoiceName)
            ? CustomerVoiceCatalog.VoiceForGender(gender)
            : request.VoiceName.Trim();
        persona.RoleId = request.RoleId;
        persona.IsActive = request.IsActive;
        await _db.SaveChangesAsync(cancellationToken);
        await _db.Entry(persona).Reference(p => p.Role).LoadAsync(cancellationToken);
        return Ok(Map(persona));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var persona = await _db.Personas.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (persona is null) return NotFound(new { message = "Persona not found." });

        var inUse = await _db.Scenarios.AnyAsync(s => s.PersonaId == id, cancellationToken);
        if (inUse)
        {
            persona.IsActive = false;
            await _db.SaveChangesAsync(cancellationToken);
            return Ok(new { message = "Persona is linked to scenarios, so it was deactivated.", softDeleted = true });
        }

        _db.Personas.Remove(persona);
        await _db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    private static PersonaDto Map(Persona p) => new()
    {
        Id = p.Id,
        Name = p.Name,
        Title = p.Title,
        Description = p.Description,
        CommunicationStyle = p.CommunicationStyle,
        Gender = p.Gender,
        VoiceName = p.VoiceName,
        RoleId = p.RoleId,
        RoleName = p.Role?.Name,
        IsActive = p.IsActive
    };
}
