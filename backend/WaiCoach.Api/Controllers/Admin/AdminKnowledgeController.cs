using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WaiCoach.Api.Data;
using WaiCoach.Api.DTOs.Admin;
using WaiCoach.Api.Entities;
using WaiCoach.Api.Services.Knowledge;

namespace WaiCoach.Api.Controllers.Admin;

[ApiController]
[Route("api/admin/knowledge-bases")]
public class AdminKnowledgeController : ControllerBase
{
    private readonly WaiCoachDbContext _db;
    private readonly IKnowledgeIngestionService _ingestion;
    private readonly IKnowledgeSearchService _search;

    public AdminKnowledgeController(
        WaiCoachDbContext db,
        IKnowledgeIngestionService ingestion,
        IKnowledgeSearchService search)
    {
        _db = db;
        _ingestion = ingestion;
        _search = search;
    }

    [HttpGet]
    [ProducesResponseType(typeof(List<KnowledgeBaseDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<List<KnowledgeBaseDto>>> List(CancellationToken cancellationToken)
    {
        var items = await _db.KnowledgeBases
            .AsNoTracking()
            .Select(k => new KnowledgeBaseDto
            {
                Id = k.Id,
                Name = k.Name,
                Description = k.Description,
                CreatedAt = k.CreatedAt,
                DocumentCount = k.Documents.Count
            })
            .OrderBy(k => k.Name)
            .ToListAsync(cancellationToken);
        return Ok(items);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(KnowledgeBaseDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<KnowledgeBaseDto>> Get(Guid id, CancellationToken cancellationToken)
    {
        var item = await _db.KnowledgeBases
            .AsNoTracking()
            .Where(k => k.Id == id)
            .Select(k => new KnowledgeBaseDto
            {
                Id = k.Id,
                Name = k.Name,
                Description = k.Description,
                CreatedAt = k.CreatedAt,
                DocumentCount = k.Documents.Count
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (item is null)
        {
            return NotFound(new { message = "Knowledge base not found." });
        }

        return Ok(item);
    }

    [HttpPost]
    [ProducesResponseType(typeof(KnowledgeBaseDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<KnowledgeBaseDto>> Create(
        [FromBody] CreateKnowledgeBaseRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var knowledgeBase = new KnowledgeBase
        {
            Id = Guid.NewGuid(),
            Name = request.Name.Trim(),
            Description = request.Description?.Trim() ?? string.Empty,
            CreatedAt = DateTime.UtcNow
        };
        _db.KnowledgeBases.Add(knowledgeBase);
        await _db.SaveChangesAsync(cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = knowledgeBase.Id }, ToDto(knowledgeBase, 0));
    }

    [HttpGet("{id:guid}/documents")]
    [ProducesResponseType(typeof(List<KnowledgeDocumentDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<List<KnowledgeDocumentDto>>> ListDocuments(
        Guid id,
        CancellationToken cancellationToken)
    {
        var exists = await _db.KnowledgeBases.AnyAsync(k => k.Id == id, cancellationToken);
        if (!exists)
        {
            return NotFound(new { message = "Knowledge base not found." });
        }

        var documents = await _db.KnowledgeDocuments
            .AsNoTracking()
            .Where(d => d.KnowledgeBaseId == id)
            .OrderBy(d => d.FileName)
            .ToListAsync(cancellationToken);
        return Ok(documents.Select(ToDocumentDto).ToList());
    }

    [HttpPost("{id:guid}/documents")]
    [RequestSizeLimit(KnowledgeIngestionService.MaxFileBytes)]
    [ProducesResponseType(typeof(KnowledgeDocumentDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<KnowledgeDocumentDto>> UploadDocument(
        Guid id,
        IFormFile file,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            return BadRequest(new { message = "Upload a .txt, .md, or .html document." });
        }

        try
        {
            await using var stream = file.OpenReadStream();
            var document = await _ingestion.IngestAsync(
                id,
                file.FileName,
                file.ContentType ?? "application/octet-stream",
                stream,
                cancellationToken);
            return CreatedAtAction(nameof(ListDocuments), new { id }, ToDocumentDto(document));
        }
        catch (KnowledgeIngestionException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpDelete("{id:guid}/documents/{documentId:guid}")]
    public async Task<IActionResult> DeleteDocument(
        Guid id,
        Guid documentId,
        CancellationToken cancellationToken)
    {
        var document = await _db.KnowledgeDocuments
            .FirstOrDefaultAsync(d => d.Id == documentId && d.KnowledgeBaseId == id, cancellationToken);
        if (document is null)
        {
            return NotFound(new { message = "Document not found." });
        }

        if (_search.IsConfigured)
        {
            await _search.DeleteDocumentChunksAsync(id, documentId, cancellationToken);
        }

        _db.KnowledgeDocuments.Remove(document);
        await _db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    private static KnowledgeBaseDto ToDto(KnowledgeBase knowledgeBase, int documentCount) => new()
    {
        Id = knowledgeBase.Id,
        Name = knowledgeBase.Name,
        Description = knowledgeBase.Description,
        CreatedAt = knowledgeBase.CreatedAt,
        DocumentCount = documentCount
    };

    private static KnowledgeDocumentDto ToDocumentDto(KnowledgeDocument document) => new()
    {
        Id = document.Id,
        KnowledgeBaseId = document.KnowledgeBaseId,
        FileName = document.FileName,
        ContentType = document.ContentType,
        Status = document.Status,
        ChunkCount = document.ChunkCount,
        ErrorMessage = document.ErrorMessage,
        CreatedAt = document.CreatedAt,
        UpdatedAt = document.UpdatedAt
    };
}
