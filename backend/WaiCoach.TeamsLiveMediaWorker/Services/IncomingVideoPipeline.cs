using System.Collections.Concurrent;
using WaiCoach.TeamsLiveMediaWorker.Models;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

/// <summary>
/// Bounded metadata queue + background pump. The video media callback must only TryEnqueue
/// and return; it must not log every frame or touch audio.
/// </summary>
public sealed class IncomingVideoPipeline
{
    public const int DefaultQueueCapacity = 60;
    public const int LogEveryNFrames = 30;

    private readonly ConcurrentQueue<IncomingVideoFrame> _queue = new();
    private readonly SemaphoreSlim _available = new(0);
    private readonly ILogger _logger;
    private readonly int _capacity;
    private int _queued;
    private int _received;
    private int _dropped;
    private int _processed;
    private int _loggedFirst;
    private int _completed;

    public IncomingVideoPipeline(ILogger logger, int queueCapacity = DefaultQueueCapacity)
    {
        _logger = logger;
        _capacity = Math.Max(1, queueCapacity);
    }

    public int ReceivedCount => Volatile.Read(ref _received);

    public int DroppedCount => Volatile.Read(ref _dropped);

    public int ProcessedCount => Volatile.Read(ref _processed);

    public bool TryEnqueue(IncomingVideoFrame frame)
    {
        Interlocked.Increment(ref _received);
        if (Volatile.Read(ref _completed) == 1)
        {
            RecordDrop();
            return false;
        }

        while (true)
        {
            var queued = Volatile.Read(ref _queued);
            if (queued >= _capacity)
            {
                RecordDrop();
                return false;
            }

            if (Interlocked.CompareExchange(ref _queued, queued + 1, queued) != queued)
            {
                continue;
            }

            _queue.Enqueue(frame);
            _available.Release();
            return true;
        }
    }

    public void Complete()
    {
        if (Interlocked.Exchange(ref _completed, 1) == 1)
        {
            return;
        }

        _available.Release();
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await _available.WaitAsync(cancellationToken).ConfigureAwait(false);
                if (_queue.TryDequeue(out var frame))
                {
                    Interlocked.Decrement(ref _queued);
                    var count = Interlocked.Increment(ref _processed);
                    LogFrame(frame, count);
                    continue;
                }

                if (Volatile.Read(ref _completed) == 1)
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            while (_queue.TryDequeue(out _))
            {
                Interlocked.Decrement(ref _queued);
            }

            _logger.LogInformation(
                "Video stopped. framesProcessed={Processed} received={Received} dropped={Dropped}",
                ProcessedCount,
                ReceivedCount,
                DroppedCount);
        }
    }

    private void RecordDrop()
    {
        var dropped = Interlocked.Increment(ref _dropped);
        if (dropped == 1 || dropped % 100 == 0)
        {
            _logger.LogWarning(
                "Incoming video queue is full; dropping frames. dropped={Dropped} received={Received}",
                dropped,
                ReceivedCount);
        }
    }

    private void LogFrame(IncomingVideoFrame frame, int count)
    {
        if (Interlocked.CompareExchange(ref _loggedFirst, 1, 0) == 0)
        {
            _logger.LogInformation(
                "Video received. firstFrame=true count={Count} format={Format} width={Width} height={Height} frameRate={FrameRate} timestamp={Timestamp} mediaSourceId={MediaSourceId} participantId={ParticipantId} socketId={SocketId}",
                count,
                frame.ColorFormat,
                frame.Width,
                frame.Height,
                frame.FrameRate,
                frame.Timestamp,
                frame.MediaSourceId,
                frame.ParticipantId,
                frame.SocketId);
            return;
        }

        if (count % LogEveryNFrames != 0)
        {
            return;
        }

        _logger.LogInformation(
            "Video received. count={Count} format={Format} width={Width} height={Height} frameRate={FrameRate} timestamp={Timestamp} mediaSourceId={MediaSourceId} participantId={ParticipantId}",
            count,
            frame.ColorFormat,
            frame.Width,
            frame.Height,
            frame.FrameRate,
            frame.Timestamp,
            frame.MediaSourceId,
            frame.ParticipantId);
    }
}
