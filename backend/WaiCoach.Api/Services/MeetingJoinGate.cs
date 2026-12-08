using System.Collections.Concurrent;

namespace WaiCoach.Api.Services;

/// <summary>
/// Stops two live-join requests for the same meeting from running at once.
/// In-process only: with more than one API instance, replace this with a shared lock (database or cache).
/// </summary>
public interface IMeetingJoinGate
{
    /// <summary>Returns a releaser when the meeting is free, or null when a join is already running.</summary>
    IDisposable? TryEnter(Guid meetingId);

    /// <summary>True while a POST /join-live request is running for this meeting.</summary>
    bool IsJoining(Guid meetingId);
}

public sealed class MeetingJoinGate : IMeetingJoinGate
{
    private readonly ConcurrentDictionary<Guid, byte> _active = new();

    public IDisposable? TryEnter(Guid meetingId)
        => _active.TryAdd(meetingId, 0) ? new Releaser(this, meetingId) : null;

    public bool IsJoining(Guid meetingId) => _active.ContainsKey(meetingId);

    private sealed class Releaser : IDisposable
    {
        private readonly MeetingJoinGate _gate;
        private readonly Guid _meetingId;
        private int _released;

        public Releaser(MeetingJoinGate gate, Guid meetingId)
        {
            _gate = gate;
            _meetingId = meetingId;
        }

        public void Dispose()
        {
            // Release only once, so a second Dispose cannot remove a newer join's entry.
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                _gate._active.TryRemove(_meetingId, out _);
            }
        }
    }
}
