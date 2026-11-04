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
    public void BuildSpeechSsml_EscapesTextAndUsesConfiguredRate()
    {
        var ssml = AzureSpeechService.BuildSpeechSsml(
            "Hello <world> & co",
            "en-US-JennyNeural",
            "en-US",
            "-10%");

        Assert.Contains("rate=\"-10%\"", ssml);
        Assert.Contains("Hello &lt;world&gt; &amp; co", ssml);
        Assert.Contains("en-US-JennyNeural", ssml);
    }

    [Fact]
    public void BuildSpeechSsml_UsesNaturalRateByDefault()
    {
        var ssml = AzureSpeechService.BuildSpeechSsml("Hello", "en-US-JennyNeural", "en-US", null);

        Assert.Contains("rate=\"0%\"", ssml);
    }

    [Fact]
    public void ReadFastTranscript_ReturnsCombinedPhraseText()
    {
        var text = AzureSpeechService.ReadFastTranscript(
            """{"combinedPhrases":[{"text":" Hello there. "}]}""");

        Assert.Equal("Hello there.", text);
    }

    [Fact]
    public void ReadFastTranscript_EmptyPhraseIsNotMissing()
    {
        var text = AzureSpeechService.ReadFastTranscript(
            """{"combinedPhrases":[{"text":"  "}]}""");

        Assert.Equal(string.Empty, text);
    }
}
