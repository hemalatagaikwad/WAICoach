namespace WaiCoach.Api.Entities;

public class KnowledgeBase
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<KnowledgeDocument> Documents { get; set; } = new List<KnowledgeDocument>();
    public ICollection<Scenario> Scenarios { get; set; } = new List<Scenario>();
}

public class KnowledgeDocument
{
    public Guid Id { get; set; }
    public Guid KnowledgeBaseId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public string Status { get; set; } = "Pending";
    public int ChunkCount { get; set; }
    public string? ErrorMessage { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public KnowledgeBase? KnowledgeBase { get; set; }
}
