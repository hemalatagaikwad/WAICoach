namespace WaiCoach.TeamsLiveMediaWorker.Models;

/// <summary>
/// One slice of 16-bit PCM audio (typically 20 ms), same shape Graph live media will use later.
/// </summary>
public sealed class AudioFrame
{
    public required byte[] Pcm { get; init; }
    public required int SampleRate { get; init; }
    public required int BitsPerSample { get; init; }
    public required int Channels { get; init; }
    public required TimeSpan Duration { get; init; }
    public int Sequence { get; init; }
    public int ByteLength => Pcm.Length;
}
