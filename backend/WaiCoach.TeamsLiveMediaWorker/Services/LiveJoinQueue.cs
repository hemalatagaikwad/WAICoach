using System.Collections.Concurrent;
using System.Threading.Channels;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

public sealed class LiveJoinQueue
{
    private readonly Channel<Guid> _channel = Channel.CreateUnbounded<Guid>();
    private readonly ConcurrentDictionary<Guid, byte> _active = new();

    /// <summary>
    /// Queues a meeting once. Returns false when that meeting is already queued or joining.
    /// </summary>
    public bool TryEnqueue(Guid meetingId)
    {
        if (!_active.TryAdd(meetingId, 0))
        {
            return false;
        }

        if (_channel.Writer.TryWrite(meetingId))
        {
            return true;
        }

        _active.TryRemove(meetingId, out _);
        return false;
    }

    public void Complete(Guid meetingId) => _active.TryRemove(meetingId, out _);

    public IAsyncEnumerable<Guid> ReadAllAsync(CancellationToken cancellationToken)
        => _channel.Reader.ReadAllAsync(cancellationToken);
}
