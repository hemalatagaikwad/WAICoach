namespace WaiCoach.TeamsLiveMediaWorker.Services;

public interface ISpeechSession : IAsyncDisposable
{
    event Action<string>? SpeechRecognized;

    event Action<string>? SpeechRecognizing;

    event Action<string>? RecognitionError;

    Task StartAsync();

    void WritePcm(byte[] pcm);

    Task StopAsync();

    void CloseInput();
}

public interface ISpeechSessionFactory
{
    ISpeechSession Create(uint sampleRate = 16000, int? segmentationSilenceTimeoutMs = null);
}
