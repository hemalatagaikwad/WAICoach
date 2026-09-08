namespace WaiCoach.Api.Options;

public sealed class LiveMediaWorkerOptions
{
    public const string SectionName = "LiveMediaWorker";

    /// <summary>TeamsLiveMediaWorker origin, e.g. http://localhost:5290</summary>
    public string NotifyUrl { get; set; } = "http://localhost:5290";
}
