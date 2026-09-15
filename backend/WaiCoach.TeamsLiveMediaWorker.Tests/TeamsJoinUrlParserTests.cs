using WaiCoach.TeamsLiveMediaWorker.Services;

namespace WaiCoach.TeamsLiveMediaWorker.Tests;

public sealed class TeamsJoinUrlParserTests
{
    [Fact]
    public void TryParse_ReadsThreadOrganizerAndTenant()
    {
        var url =
            "https://teams.microsoft.com/l/meetup-join/19%3ameeting_abc%40thread.v2/0?context=%7B%22Tid%22%3A%22tenant-1%22%2C%22Oid%22%3A%22organizer-1%22%7D";

        Assert.True(TeamsJoinUrlParser.TryParse(url, out var info));
        Assert.Equal("19:meeting_abc@thread.v2", info.ThreadId);
        Assert.Equal("0", info.MessageId);
        Assert.Equal("tenant-1", info.TenantId);
        Assert.Equal("organizer-1", info.OrganizerId);
    }

    [Fact]
    public void TryParse_ReadsDoubleEncodedContext()
    {
        var inner = Uri.EscapeDataString("""{"Tid":"tenant-2","Oid":"organizer-2"}""");
        var url =
            $"https://teams.microsoft.com/l/meetup-join/19%3ameeting_xyz%40thread.v2/0?context={Uri.EscapeDataString(inner)}";

        Assert.True(TeamsJoinUrlParser.TryParse(url, out var info));
        Assert.Equal("tenant-2", info.TenantId);
        Assert.Equal("organizer-2", info.OrganizerId);
    }

    [Fact]
    public void TryParse_RejectsJoinUrlWithoutOrganizer()
    {
        var url = "https://teams.microsoft.com/l/meetup-join/19%3ameeting_abc%40thread.v2/0";
        Assert.False(TeamsJoinUrlParser.TryParse(url, out _));
    }

    [Fact]
    public void TryParse_RejectsNonTeamsUrls()
    {
        Assert.False(TeamsJoinUrlParser.TryParse("https://example.com/meet", out _));
        Assert.False(TeamsJoinUrlParser.TryParse(null, out _));
    }
}
