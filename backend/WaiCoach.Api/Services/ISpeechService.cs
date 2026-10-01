namespace WaiCoach.Api.Services;

public interface ISpeechService
{
    /// <summary>
    /// Converts audio bytes to text using Azure Speech-to-Text.
    /// Preferred input for the POC test endpoint: WAV (PCM 16-bit, 16 kHz, mono).
    /// </summary>
    Task<string> SpeechToTextAsync(
        byte[] audioContent,
        string? contentType = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Converts text to speech audio bytes using Azure Text-to-Speech.
    /// Returns MP3 audio bytes by default.
    /// </summary>
    Task<byte[]> TextToSpeechAsync(
        string text,
        CancellationToken cancellationToken = default,
        string? voiceName = null);

    /// <summary>WAV PCM 16 kHz 16-bit mono for Graph playPrompt.</summary>
    Task<byte[]> TextToSpeechWavAsync(
        string text,
        CancellationToken cancellationToken = default,
        string? voiceName = null);
}
