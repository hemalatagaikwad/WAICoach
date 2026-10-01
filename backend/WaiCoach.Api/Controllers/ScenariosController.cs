using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WaiCoach.Api.Data;
using WaiCoach.Api.DTOs;
using WaiCoach.Api.Services;

namespace WaiCoach.Api.Controllers;

[ApiController]
[Route("api/scenarios")]
public class ScenariosController : ControllerBase
{
    private readonly WaiCoachDbContext _db;
    private readonly IScenarioVoiceResolver _voiceResolver;

    public ScenariosController(WaiCoachDbContext db, IScenarioVoiceResolver voiceResolver)
    {
        _db = db;
        _voiceResolver = voiceResolver;
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<ScenarioDto>>> GetScenarios(CancellationToken cancellationToken)
    {
        var scenarios = await _db.Scenarios
            .AsNoTracking()
            .Include(s => s.Persona)
            .OrderBy(s => s.Name)
            .ToListAsync(cancellationToken);

        return Ok(scenarios.Select(s => s.ToDto(s.Persona, _voiceResolver.Resolve(s, s.Persona))));
    }
}
