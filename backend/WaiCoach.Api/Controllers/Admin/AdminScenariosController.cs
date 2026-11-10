using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WaiCoach.Api.Data;
using WaiCoach.Api.DTOs.Admin;
using WaiCoach.Api.Entities;
using WaiCoach.Api.Services;

namespace WaiCoach.Api.Controllers.Admin;

[ApiController]
[Route("api/admin/scenarios")]
public class AdminScenariosController : ControllerBase
{
    private readonly WaiCoachDbContext _db;

    public AdminScenariosController(WaiCoachDbContext db)
    {
        _db = db;
    }

    [HttpGet]
    [ProducesResponseType(typeof(List<AdminScenarioDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<List<AdminScenarioDto>>> List(
        [FromQuery] string? role,
        [FromQuery] string? difficulty,
        [FromQuery] string? keyword,
        [FromQuery] string? status,
        CancellationToken cancellationToken)
    {
        var query = _db.Scenarios.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(role))
        {
            query = query.Where(s => s.Role == role);
        }

        if (!string.IsNullOrWhiteSpace(difficulty))
        {
            query = query.Where(s => s.Difficulty == difficulty);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(s => s.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var term = keyword.Trim().ToLower();
            query = query.Where(s =>
                s.Name.ToLower().Contains(term) || s.Objective.ToLower().Contains(term));
        }

        var items = await query.OrderBy(s => s.Name).ToListAsync(cancellationToken);
        return Ok(items.Select(AdminQueryHelper.ToAdminScenarioDto).ToList());
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(AdminScenarioDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AdminScenarioDto>> Get(Guid id, CancellationToken cancellationToken)
    {
        var scenario = await _db.Scenarios.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (scenario is null)
        {
            return NotFound(new { message = "Scenario not found." });
        }

        return Ok(AdminQueryHelper.ToAdminScenarioDto(scenario));
    }

    [HttpPost]
    [ProducesResponseType(typeof(AdminScenarioDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<AdminScenarioDto>> Create(
        [FromBody] UpsertScenarioRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        if (!IsValidDifficulty(request.Difficulty))
        {
            return BadRequest(new { message = "Difficulty must be Green, Yellow, or Red." });
        }

        var voiceError = ValidateVoiceFields(request);
        if (voiceError is not null)
        {
            return BadRequest(new { message = voiceError });
        }

        var practiceTypeError = ValidatePracticeType(request);
        if (practiceTypeError is not null)
        {
            return BadRequest(new { message = practiceTypeError });
        }

        if (request.KnowledgeBaseId is Guid knowledgeBaseId)
        {
            var kbExists = await _db.KnowledgeBases.AnyAsync(k => k.Id == knowledgeBaseId, cancellationToken);
            if (!kbExists)
            {
                return BadRequest(new { message = "Knowledge base not found." });
            }
        }

        var scenario = MapToEntity(new Scenario { Id = Guid.NewGuid() }, request);
        _db.Scenarios.Add(scenario);
        await _db.SaveChangesAsync(cancellationToken);

        return CreatedAtAction(nameof(Get), new { id = scenario.Id }, AdminQueryHelper.ToAdminScenarioDto(scenario));
    }

    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(AdminScenarioDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AdminScenarioDto>> Update(
        Guid id,
        [FromBody] UpsertScenarioRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        if (!IsValidDifficulty(request.Difficulty))
        {
            return BadRequest(new { message = "Difficulty must be Green, Yellow, or Red." });
        }

        var voiceError = ValidateVoiceFields(request);
        if (voiceError is not null)
        {
            return BadRequest(new { message = voiceError });
        }

        var practiceTypeError = ValidatePracticeType(request);
        if (practiceTypeError is not null)
        {
            return BadRequest(new { message = practiceTypeError });
        }

        if (request.KnowledgeBaseId is Guid knowledgeBaseId)
        {
            var kbExists = await _db.KnowledgeBases.AnyAsync(k => k.Id == knowledgeBaseId, cancellationToken);
            if (!kbExists)
            {
                return BadRequest(new { message = "Knowledge base not found." });
            }
        }

        var scenario = await _db.Scenarios.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (scenario is null)
        {
            return NotFound(new { message = "Scenario not found." });
        }

        MapToEntity(scenario, request);
        await _db.SaveChangesAsync(cancellationToken);
        return Ok(AdminQueryHelper.ToAdminScenarioDto(scenario));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var scenario = await _db.Scenarios.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (scenario is null)
        {
            return NotFound(new { message = "Scenario not found." });
        }

        var hasSessions = await _db.PracticeSessions.AnyAsync(s => s.ScenarioId == id, cancellationToken);
        if (hasSessions)
        {
            scenario.Status = "Inactive";
            await _db.SaveChangesAsync(cancellationToken);
            return Ok(new
            {
                message = "Scenario is in use, so it was deactivated (soft delete).",
                softDeleted = true
            });
        }

        _db.Scenarios.Remove(scenario);
        await _db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    [HttpGet("{id:guid}/golden-rules")]
    [ProducesResponseType(typeof(GoldenRulesDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<GoldenRulesDto>> GetGoldenRules(Guid id, CancellationToken cancellationToken)
    {
        var scenario = await _db.Scenarios.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (scenario is null)
        {
            return NotFound(new { message = "Scenario not found." });
        }

        var dto = AdminQueryHelper.ToAdminScenarioDto(scenario);
        return Ok(new GoldenRulesDto
        {
            ScenarioId = dto.Id,
            Role = dto.Role,
            ScenarioName = dto.Name,
            GoldenRules = dto.GoldenRules
        });
    }

    [HttpPut("{id:guid}/golden-rules")]
    [ProducesResponseType(typeof(GoldenRulesDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<GoldenRulesDto>> UpdateGoldenRules(
        Guid id,
        [FromBody] UpdateGoldenRulesRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var scenario = await _db.Scenarios.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (scenario is null)
        {
            return NotFound(new { message = "Scenario not found." });
        }

        var cleaned = request.GoldenRules
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Select(r => r.Trim())
            .ToList();

        scenario.GoldenRules = JsonSerializer.Serialize(cleaned);
        await _db.SaveChangesAsync(cancellationToken);

        return Ok(new GoldenRulesDto
        {
            ScenarioId = scenario.Id,
            Role = scenario.Role,
            ScenarioName = scenario.Name,
            GoldenRules = cleaned
        });
    }

    private static bool IsValidDifficulty(string difficulty)
        => difficulty is "Green" or "Yellow" or "Red";

    private static string? ValidateVoiceFields(UpsertScenarioRequest request)
    {
        if (!CustomerVoiceCatalog.IsValidGender(request.PersonaGender))
        {
            return "Persona gender must be Male, Female, or Neutral.";
        }

        return null;
    }

    private static string? ValidatePracticeType(UpsertScenarioRequest request)
        => ScenarioPracticeTypes.Normalize(request.PracticeType) is null
            ? "Practice type must be RolePlay or Interview."
            : null;

    private static Scenario MapToEntity(Scenario scenario, UpsertScenarioRequest request)
    {
        var gender = CustomerVoiceCatalog.NormalizeGender(request.PersonaGender);
        scenario.Role = request.Role.Trim();
        scenario.Name = request.Name.Trim();
        scenario.Objective = request.Objective.Trim();
        scenario.Difficulty = request.Difficulty.Trim();
        scenario.PersonaName = request.PersonaName.Trim();
        scenario.PersonaRole = request.PersonaRole.Trim();
        scenario.PersonaDescription = request.PersonaDescription.Trim();
        scenario.SystemPrompt = request.SystemPrompt.Trim();
        scenario.GoldenRules = JsonSerializer.Serialize(
            request.GoldenRules.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r.Trim()).ToList());
        scenario.DurationMinutes = request.DurationMinutes;
        scenario.Status = string.IsNullOrWhiteSpace(request.Status) ? "Active" : request.Status.Trim();
        scenario.PracticeType = ScenarioPracticeTypes.Normalize(request.PracticeType) ?? ScenarioPracticeTypes.RolePlay;
        scenario.PersonaGender = gender;
        scenario.VoiceName = string.IsNullOrWhiteSpace(request.VoiceName)
            ? CustomerVoiceCatalog.VoiceForGender(gender)
            : request.VoiceName.Trim();
        scenario.PersonaId = request.PersonaId;
        scenario.RubricId = request.RubricId;
        scenario.KnowledgeBaseId = request.KnowledgeBaseId;
        return scenario;
    }
}
