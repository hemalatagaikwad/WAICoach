using Microsoft.AspNetCore.Mvc;
using WaiCoach.Api.DTOs.Admin;
using WaiCoach.Api.Services;

namespace WaiCoach.Api.Controllers.Admin;

/// <summary>Azure Speech customer voice catalog for persona/scenario admin UI.</summary>
[ApiController]
[Route("api/admin/voices")]
public class AdminVoicesController : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(CustomerVoiceCatalogDto), StatusCodes.Status200OK)]
    public ActionResult<CustomerVoiceCatalogDto> List()
        => Ok(new CustomerVoiceCatalogDto
        {
            Genders = CustomerVoiceCatalog.Genders.ToList(),
            Voices = CustomerVoiceCatalog.All.ToList(),
        });
}

public sealed class CustomerVoiceCatalogDto
{
    public List<CustomerGenderOptionDto> Genders { get; set; } = new();
    public List<CustomerVoiceOptionDto> Voices { get; set; } = new();
}
