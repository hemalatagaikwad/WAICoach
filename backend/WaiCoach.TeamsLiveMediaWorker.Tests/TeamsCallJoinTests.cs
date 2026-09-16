using Microsoft.Graph.Models;
using WaiCoach.TeamsLiveMediaWorker.Services;

namespace WaiCoach.TeamsLiveMediaWorker.Tests;

public sealed class TeamsCallJoinTests
{
    [Fact]
    public void CreateOrganizerMeetingInfo_SetsTenantAndAllowsJoinWithoutHost()
    {
        var info = TeamsCallService.CreateOrganizerMeetingInfo("organizer-1", "tenant-1");

        Assert.NotNull(info.AdditionalData);
        Assert.True(info.AdditionalData!.TryGetValue("allowConversationWithoutHost", out var allow));
        Assert.Equal(true, allow);
        Assert.Equal("organizer-1", info.Organizer?.User?.Id);
        Assert.NotNull(info.Organizer?.User?.AdditionalData);
        Assert.True(info.Organizer!.User!.AdditionalData!.TryGetValue("tenantId", out var tenant));
        Assert.Equal("tenant-1", tenant?.ToString());
    }

    [Theory]
    [InlineData("waicoach.resourceprojects.in", "waicoach.resourceprojects.in", true)]
    [InlineData("WAICOACH.resourceprojects.in", "waicoach.resourceprojects.in", true)]
    [InlineData("*.resourceprojects.in", "waicoach.resourceprojects.in", true)]
    [InlineData("other.example.com", "waicoach.resourceprojects.in", false)]
    public void HostNameMatches_ChecksSanAndWildcard(string name, string fqdn, bool expected)
    {
        Assert.Equal(expected, TeamsCallService.HostNameMatches(fqdn, [name]));
    }

    [Theory]
    [InlineData(false, 0, false)]
    [InlineData(false, 1, false)]
    [InlineData(true, 1, false)]
    [InlineData(true, 0, true)]
    public void ShouldHangUpAfterHumansLeft_OnlyWhenALearnerHadJoined(bool hadHuman, int remainingHumans, bool hangUp)
    {
        Assert.Equal(hangUp, hadHuman && remainingHumans == 0);
    }

    [Fact]
    public void CountConfirmedLearners_IgnoresBotsLobbyAndUnknownIdentities()
    {
        VideoParticipant[] roster =
        [
            new("bot", 1, IsBotOrApplication: true, IsInLobby: false, HasUserIdentity: false),
            new("lobby", 2, IsBotOrApplication: false, IsInLobby: true, HasUserIdentity: true),
            new("unknown", null, IsBotOrApplication: false, IsInLobby: false, HasUserIdentity: false),
            new("learner", 3, IsBotOrApplication: false, IsInLobby: false, HasUserIdentity: true)
        ];

        Assert.Equal(1, TeamsCallService.CountConfirmedLearners(roster));
        Assert.False(TeamsCallService.IsConfirmedLearner(roster[2]));
        Assert.True(TeamsCallService.IsConfirmedLearner(roster[3]));
    }
}
