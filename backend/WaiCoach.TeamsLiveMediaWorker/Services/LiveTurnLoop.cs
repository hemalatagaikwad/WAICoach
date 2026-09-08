using Microsoft.Extensions.Options;
using WaiCoach.TeamsLiveMediaWorker.Configuration;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

/// <summary>
/// Multi-turn STT → existing Conversation AI → TTS. Uses IsPlaying to ignore TTS echo on a live socket.
/// Does not use Graph recordResponse.
/// </summary>
public sealed class LiveTurnLoop
{
    private static readonly string[] DefaultLocalUtterances =
    [
        SpeechToTextService.TestUtterance,
        "What should we cover first in the kickoff?"
    ];

    private readonly AudioProcessor _audio;
    private readonly SpeechToTextService _stt;
    private readonly TextToSpeechService _tts;
    private readonly LiveConversationHost _conversation;
    private readonly TeamsMediaService _teamsMedia;
    private readonly TeamsMediaOptions _options;
    private readonly ILogger<LiveTurnLoop> _logger;
    private readonly ILoggerFactory _loggerFactory;
    private readonly AzureSpeechOptions _speech;
    private readonly SemaphoreSlim _turnGate = new(1, 1);

    public LiveTurnLoop(
        AudioProcessor audio,
        SpeechToTextService stt,
        TextToSpeechService tts,
        LiveConversationHost conversation,
        TeamsMediaService teamsMedia,
        IOptions<TeamsMediaOptions> options,
        IOptions<AzureSpeechOptions> speech,
        ILogger<LiveTurnLoop> logger,
        ILoggerFactory loggerFactory)
    {
        _audio = audio;
        _stt = stt;
        _tts = tts;
        _conversation = conversation;
        _teamsMedia = teamsMedia;
        _options = options.Value;
        _speech = speech.Value;
        _logger = logger;
        _loggerFactory = loggerFactory;
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (_teamsMedia.HasLiveSocket)
        {
            await RunLiveTurnsAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        await RunLocalTestTurnsAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task RunLocalTestTurnsAsync(CancellationToken cancellationToken)
    {
        var turns = Math.Clamp(_options.MaxTestTurns, 1, 5);
        _logger.LogInformation(
            "Phase 8 local multi-turn: {Turns} turns on one practice session (no Teams live socket).",
            turns);

        for (var i = 0; i < turns; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var phrase = DefaultLocalUtterances[Math.Min(i, DefaultLocalUtterances.Length - 1)];
            var spoken = await _tts.SynthesizePcmAsync(phrase, cancellationToken).ConfigureAwait(false);
            var frames = spoken is { Length: > 0 }
                ? _audio.ToFrames(spoken, 16000)
                : _audio.ReadTestFrames();
            var transcript = await _stt.TranscribeFramesAsync(frames, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(transcript))
            {
                _logger.LogInformation("Phase 8 turn {Turn}: STT returned no text.", i + 1);
                continue;
            }

            _logger.LogInformation("Phase 8 turn {Turn} learner: {Transcript}", i + 1, transcript);
            await HandleTranscriptAsync(transcript, i + 1, cancellationToken).ConfigureAwait(false);
        }

        _logger.LogInformation("Phase 8 local multi-turn finished.");
    }

    private async Task RunLiveTurnsAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_speech.SubscriptionKey))
        {
            _logger.LogWarning("Phase 8 live listen needs Azure Speech keys.");
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            return;
        }

        await using var listen = new StreamingSpeechSession(
            _speech,
            _loggerFactory.CreateLogger<StreamingSpeechSession>());
        listen.SpeechRecognized += text =>
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await HandleTranscriptAsync(text, 0, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Phase 8 live turn failed.");
                }
            }, CancellationToken.None);
        };

        _teamsMedia.SetIncomingHandler(pcm =>
        {
            if (!_teamsMedia.IsPlaying)
            {
                listen.WritePcm(pcm);
            }
        });

        await listen.StartAsync().ConfigureAwait(false);
        _logger.LogInformation("Phase 8 live multi-turn listening on the Teams audio socket. Speak, then wait for the AI; TTS echo is ignored via IsPlaying.");

        try
        {
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _teamsMedia.SetIncomingHandler(null);
        }
    }

    private async Task HandleTranscriptAsync(string transcript, int turnNumber, CancellationToken cancellationToken)
    {
        await _turnGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var turn = await _conversation.ReplyToTranscriptAsync(transcript, cancellationToken).ConfigureAwait(false);
            if (turn is null || string.IsNullOrWhiteSpace(turn.AiText))
            {
                return;
            }

            var pcm = await _tts.SynthesizePcmAsync(turn.AiText, cancellationToken).ConfigureAwait(false);
            if (pcm is not { Length: > 0 })
            {
                return;
            }

            var file = turnNumber > 0 ? $"phase8-turn{turnNumber}.wav" : "phase8-live.wav";
            _tts.WriteWavFile(pcm, fileName: file);
            await _teamsMedia.SendPcmAsync(pcm, _options.FrameDurationMilliseconds, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _turnGate.Release();
        }
    }
}
