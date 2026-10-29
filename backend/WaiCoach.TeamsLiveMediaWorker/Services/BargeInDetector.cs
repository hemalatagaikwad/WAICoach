namespace WaiCoach.TeamsLiveMediaWorker.Services;

/// <summary>
/// Detects a real participant interruption while the coach is speaking. A single
/// loud frame, a click, or a short acknowledgement is insufficient: voiced audio
/// must be sustained, allowing only brief natural gaps between speech frames.
/// </summary>
internal sealed class BargeInDetector
{
    private readonly TimeSpan _requiredSpeech;
    private readonly TimeSpan _maximumSilentGap;
    private DateTime? _speechStartedAt;
    private DateTime? _lastVoicedAt;

    public BargeInDetector(int sustainedSpeechMilliseconds, int maximumSilentGapMilliseconds)
    {
        _requiredSpeech = TimeSpan.FromMilliseconds(Math.Clamp(sustainedSpeechMilliseconds, 100, 3000));
        _maximumSilentGap = TimeSpan.FromMilliseconds(Math.Clamp(maximumSilentGapMilliseconds, 0, 1000));
    }

    public void Reset()
    {
        _speechStartedAt = null;
        _lastVoicedAt = null;
    }

    public bool AddFrame(bool containsVoice, DateTime utcNow)
    {
        if (!containsVoice)
        {
            if (_lastVoicedAt is not null && utcNow - _lastVoicedAt.Value > _maximumSilentGap)
            {
                Reset();
            }

            return false;
        }

        if (_lastVoicedAt is null || utcNow - _lastVoicedAt.Value > _maximumSilentGap)
        {
            _speechStartedAt = utcNow;
        }

        _lastVoicedAt = utcNow;
        return _speechStartedAt is not null && utcNow - _speechStartedAt.Value >= _requiredSpeech;
    }
}
