namespace WaiCoach.Api.DTOs;

public class DashboardStatsDto
{
    public string UserName { get; set; } = string.Empty;
    public int TotalSessions { get; set; }
    public int CompletedSessions { get; set; }
    public double? AverageScore { get; set; }
}
