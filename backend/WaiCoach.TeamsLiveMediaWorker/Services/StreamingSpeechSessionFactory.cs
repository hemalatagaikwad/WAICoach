using Microsoft.Extensions.Options;
using WaiCoach.TeamsLiveMediaWorker.Configuration;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

public sealed class StreamingSpeechSessionFactory : ISpeechSessionFactory
{
    private readonly AzureSpeechOptions _options;
    private readonly ILoggerFactory _loggerFactory;

    public StreamingSpeechSessionFactory(
        IOptions<AzureSpeechOptions> options,
        ILoggerFactory loggerFactory)
    {
        _options = options.Value;
        _loggerFactory = loggerFactory;
    }

    public ISpeechSession Create(uint sampleRate = 16000, int? segmentationSilenceTimeoutMs = null)
        => new StreamingSpeechSession(
            _options,
            _loggerFactory.CreateLogger<StreamingSpeechSession>(),
            sampleRate,
            segmentationSilenceTimeoutMs);
}
