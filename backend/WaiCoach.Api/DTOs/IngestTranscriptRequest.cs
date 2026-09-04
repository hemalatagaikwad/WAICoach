using System.ComponentModel.DataAnnotations;

namespace WaiCoach.Api.DTOs;

public class TranscriptLineDto
{
    /// <summary>User, AI, Customer, or a display name. User-like speakers are stored as User.</summary>
    [Required]
    public string Speaker { get; set; } = string.Empty;

    [Required]
    public string Text { get; set; } = string.Empty;
}

public class IngestTranscriptRequest
{
    /// <summary>Plain transcript when structured lines are not available.</summary>
    public string? Transcript { get; set; }

    public List<TranscriptLineDto>? Lines { get; set; }

    /// <summary>When true, run the feedback agent after ingest (default true).</summary>
    public bool CompleteAndEvaluate { get; set; } = true;
}
