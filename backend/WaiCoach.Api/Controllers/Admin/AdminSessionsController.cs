using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WaiCoach.Api.Data;
using WaiCoach.Api.DTOs.Admin;
using WaiCoach.Api.Services;

namespace WaiCoach.Api.Controllers.Admin;

[ApiController]
[Route("api/admin/sessions")]
public class AdminSessionsController : ControllerBase
{
    private readonly WaiCoachDbContext _db;

    public AdminSessionsController(WaiCoachDbContext db)
    {
        _db = db;
    }

    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<AdminSessionListItemDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<AdminSessionListItemDto>>> List(
        [FromQuery] Guid? participantId,
        [FromQuery] string? role,
        [FromQuery] Guid? scenarioId,
        [FromQuery] string? status,
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        [FromQuery] string sort = "startedAt_desc",
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        CancellationToken cancellationToken = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = AdminQueryHelper.FilterSessions(_db, role, scenarioId, from, to);

        if (participantId.HasValue)
        {
            query = query.Where(s => s.UserId == participantId.Value);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(s => s.Status == status);
        }

        query = sort switch
        {
            "startedAt_asc" => query.OrderBy(s => s.StartedAt),
            "score_desc" => query.OrderByDescending(s => s.Feedback != null ? s.Feedback.OverallScore : int.MinValue),
            "score_asc" => query.OrderBy(s => s.Feedback != null ? s.Feedback.OverallScore : int.MaxValue),
            _ => query.OrderByDescending(s => s.StartedAt)
        };

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return Ok(new PagedResult<AdminSessionListItemDto>
        {
            Items = items.Select(AdminQueryHelper.ToAdminSessionListItem).ToList(),
            Page = page,
            PageSize = pageSize,
            TotalCount = total
        });
    }
}
