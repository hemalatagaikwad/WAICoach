namespace WaiCoach.TeamsLiveMediaWorker.Services;

/// <summary>
/// Collects arbitrary PCM chunks into fixed-size Teams frames (16 kHz 16-bit mono 20 ms = 640 bytes).
/// </summary>
public sealed class PcmFrameAssembler
{
    public const int Pcm16KMono20MsBytes = 16000 * 2 * 20 / 1000;

    private readonly int _frameBytes;
    private readonly List<byte> _buffer = [];

    public PcmFrameAssembler(int frameBytes = Pcm16KMono20MsBytes)
    {
        if (frameBytes <= 0 || frameBytes % 2 != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frameBytes), "Frame size must be a positive even byte count.");
        }

        _frameBytes = frameBytes;
    }

    public int FrameBytes => _frameBytes;

    public int BufferedBytes => _buffer.Count;

    public IEnumerable<byte[]> Push(byte[]? chunk)
    {
        if (chunk is not { Length: > 0 })
        {
            yield break;
        }

        _buffer.AddRange(chunk);
        while (_buffer.Count >= _frameBytes)
        {
            var frame = new byte[_frameBytes];
            _buffer.CopyTo(0, frame, 0, _frameBytes);
            _buffer.RemoveRange(0, _frameBytes);
            yield return frame;
        }
    }

    public byte[]? Flush(bool padWithSilence)
    {
        if (_buffer.Count == 0)
        {
            return null;
        }

        if (!padWithSilence)
        {
            var leftover = _buffer.ToArray();
            _buffer.Clear();
            return leftover;
        }

        var frame = new byte[_frameBytes];
        _buffer.CopyTo(0, frame, 0, _buffer.Count);
        _buffer.Clear();
        return frame;
    }
}
