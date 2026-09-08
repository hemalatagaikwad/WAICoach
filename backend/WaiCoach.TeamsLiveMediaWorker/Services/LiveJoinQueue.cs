using System.Threading.Channels;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

public sealed class LiveJoinQueue
{
    private readonly Channel<Guid> _channel = Channel.CreateUnbounded<Guid>();

    public ValueTask EnqueueAsync(Guid meetingId, CancellationToken cancellationToken = default)
        => _channel.Writer.WriteAsync(meetingId, cancellationToken);

    public IAsyncEnumerable<Guid> ReadAllAsync(CancellationToken cancellationToken)
        => _channel.Reader.ReadAllAsync(cancellationToken);
}
