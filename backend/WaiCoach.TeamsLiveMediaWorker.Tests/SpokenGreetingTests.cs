using WaiCoach.TeamsLiveMediaWorker.Services;

namespace WaiCoach.TeamsLiveMediaWorker.Tests;

public sealed class SpokenGreetingTests
{
    [Fact]
    public void SpokenGreeting_UsesPersonaWhenPresent()
    {
        var line = LiveConversationHost.SpokenGreeting("Priya", "hiring manager");

        Assert.Equal(
            "Hi, I'm Priya, the hiring manager. Please start with a short introduction about yourself.",
            line);
    }

    [Fact]
    public void SpokenGreeting_UsesDefaultsWhenPersonaIsMissing()
    {
        var line = LiveConversationHost.SpokenGreeting("  ", null);

        Assert.Equal(
            "Hi, I'm your coach, the interviewer. Please start with a short introduction about yourself.",
            line);
    }
}
