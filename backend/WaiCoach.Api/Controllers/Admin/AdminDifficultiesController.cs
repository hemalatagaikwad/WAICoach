using Microsoft.AspNetCore.Mvc;
using WaiCoach.Api.DTOs.Admin;

namespace WaiCoach.Api.Controllers.Admin;

/// <summary>Fixed difficulty master — read-only (Green / Yellow / Red).</summary>
[ApiController]
[Route("api/admin/difficulties")]
public class AdminDifficultiesController : ControllerBase
{
    private static readonly IReadOnlyList<DifficultyDto> Difficulties =
    [
        new()
        {
            Code = "Green",
            Name = "Green",
            Description = "Supportive customer; patient and constructive."
        },
        new()
        {
            Code = "Yellow",
            Name = "Yellow",
            Description = "Cautious customer; needs more reassurance and clarity."
        },
        new()
        {
            Code = "Red",
            Name = "Red",
            Description = "Challenging customer; skeptical and time-pressured."
        }
    ];

    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<DifficultyDto>), StatusCodes.Status200OK)]
    public ActionResult<IEnumerable<DifficultyDto>> List() => Ok(Difficulties);
}
