namespace WaiCoach.Api.DTOs;

public class TeamsMeetingJoinInfo
{
    public string? OnlineMeetingId { get; set; }
    public string? JoinUrl { get; set; }
    public string? ThreadId { get; set; }
    public string MessageId { get; set; } = "0";
    public string? OrganizerId { get; set; }
    public string? OrganizerTenantId { get; set; }
    public string? JoinMeetingId { get; set; }
    public string? Passcode { get; set; }

    public bool CanJoinWithOrganizer =>
        !string.IsNullOrWhiteSpace(ThreadId) && !string.IsNullOrWhiteSpace(OrganizerId);

    public bool CanJoinWithMeetingId => !string.IsNullOrWhiteSpace(JoinMeetingId);
}
