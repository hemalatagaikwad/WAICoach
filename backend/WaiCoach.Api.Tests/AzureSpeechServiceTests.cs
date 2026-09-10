using WaiCoach.Api.Services;

namespace WaiCoach.Api.Tests;

public class AzureSpeechServiceTests
{
    [Fact]
    public void TrimPcm16Silence_RemovesLeadingAndTrailingQuietSamples()
    {
        var pcm = new byte[20];
        BitConverter.GetBytes((short)8000).CopyTo(pcm, 8);
        BitConverter.GetBytes((short)-8000).CopyTo(pcm, 10);

        var trimmed = AzureSpeechService.TrimPcm16Silence(pcm, absThreshold: 512, padSamples: 1);

        Assert.True(trimmed.Length < pcm.Length);
        Assert.True(trimmed.Length >= 4);
    }

    [Fact]
    public void BuildFasterSpeechSsml_EscapesTextAndSetsRate()
    {
        var ssml = AzureSpeechService.BuildFasterSpeechSsml("Hello <world> & co", "en-US-JennyNeural", "en-US");

        Assert.Contains("rate=\"+20%\"", ssml);
        Assert.Contains("Hello &lt;world&gt; &amp; co", ssml);
        Assert.Contains("en-US-JennyNeural", ssml);
    }
}
