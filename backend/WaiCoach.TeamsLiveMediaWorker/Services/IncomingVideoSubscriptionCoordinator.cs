namespace WaiCoach.TeamsLiveMediaWorker.Services;

public readonly record struct VideoParticipant(
    string Id,
    uint? VideoMediaSourceId,
    bool IsBotOrApplication,
    bool IsInLobby,
    bool HasUserIdentity = false);

public enum VideoSubscriptionAction
{
    None,
    Subscribe,
    Unsubscribe,
    Replace
}

public readonly record struct VideoSubscriptionChange(
    VideoSubscriptionAction Action,
    string? ParticipantId,
    uint MediaSourceId);

/// <summary>
/// Per-participant main-video subscription (one IVideoSocket). Mixed/composite video is not
/// used because Microsoft.Skype.Bots.Media 1.27 exposes Subscribe(MediaSourceId) from the roster,
/// not a mixed camera mosaic.
/// </summary>
public sealed class IncomingVideoSubscriptionCoordinator
{
    public string? SubscribedParticipantId { get; private set; }

    public uint? SubscribedMediaSourceId { get; private set; }

    public VideoSubscriptionChange Evaluate(IReadOnlyList<VideoParticipant> roster, bool receiveActive)
    {
        if (!receiveActive)
        {
            return ClearIfSubscribed();
        }

        var candidates = new List<VideoParticipant>();
        foreach (var participant in roster)
        {
            if (participant.IsBotOrApplication || participant.IsInLobby)
            {
                continue;
            }

            if (participant.VideoMediaSourceId is uint sourceId && sourceId != 0)
            {
                candidates.Add(participant);
            }
        }

        if (SubscribedParticipantId is string currentId
            && SubscribedMediaSourceId is uint currentSource
            && candidates.Any(p => p.Id == currentId && p.VideoMediaSourceId == currentSource))
        {
            return new VideoSubscriptionChange(VideoSubscriptionAction.None, currentId, currentSource);
        }

        if (candidates.Count == 0)
        {
            return ClearIfSubscribed();
        }

        var next = candidates[0];
        var nextSource = next.VideoMediaSourceId!.Value;
        if (SubscribedParticipantId is not null)
        {
            SubscribedParticipantId = next.Id;
            SubscribedMediaSourceId = nextSource;
            return new VideoSubscriptionChange(VideoSubscriptionAction.Replace, next.Id, nextSource);
        }

        SubscribedParticipantId = next.Id;
        SubscribedMediaSourceId = nextSource;
        return new VideoSubscriptionChange(VideoSubscriptionAction.Subscribe, next.Id, nextSource);
    }

    public void Reset()
    {
        SubscribedParticipantId = null;
        SubscribedMediaSourceId = null;
    }

    private VideoSubscriptionChange ClearIfSubscribed()
    {
        if (SubscribedParticipantId is null)
        {
            return new VideoSubscriptionChange(VideoSubscriptionAction.None, null, 0);
        }

        var previousId = SubscribedParticipantId;
        var previousSource = SubscribedMediaSourceId ?? 0;
        Reset();
        return new VideoSubscriptionChange(VideoSubscriptionAction.Unsubscribe, previousId, previousSource);
    }
}
