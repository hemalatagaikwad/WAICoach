namespace WaiCoach.Api.Options;

public sealed class LiveMediaWorkerOptions
{
    public const string SectionName = "LiveMediaWorker";

    /// <summary>TeamsLiveMediaWorker origin, e.g. http://localhost:5290</summary>
    public string NotifyUrl { get; set; } = "http://localhost:5290";

    /// <summary>Tried when NotifyUrl times out or returns a non-success status.</summary>
    public string? FallbackNotifyUrl { get; set; }

    /// <summary>
    /// When live meeting audio does not attach, ring the learner with a one-to-one Teams call.
    /// </summary>
    public bool FallbackToOneToOneCall { get; set; } = true;

    public IReadOnlyList<string> NotifyCandidates()
    {
        var urls = new List<string>();
        foreach (var raw in new[] { NotifyUrl, FallbackNotifyUrl })
        {
            var value = raw?.Trim().TrimEnd('/');
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            if (!urls.Exists(existing => string.Equals(existing, value, StringComparison.OrdinalIgnoreCase)))
            {
                urls.Add(value);
            }
        }

        return urls;
    }
}
