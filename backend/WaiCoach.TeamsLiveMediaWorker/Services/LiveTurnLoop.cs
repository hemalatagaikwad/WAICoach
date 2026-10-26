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
    private readonly ITextToSpeechService _tts;
    private readonly LiveConversationHost _conversation;
    private readonly TeamsMediaService _teamsMedia;
    private readonly LiveAudioPipeline _livePipeline;
    private readonly TeamsMediaOptions _options;
    private readonly ILogger<LiveTurnLoop> _logger;
    private readonly AzureSpeechOptions _speech;
    private readonly SemaphoreSlim _turnGate = new(1, 1);
    private static readonly TimeSpan OpeningSettleDelay = TimeSpan.FromSeconds(3);

    public LiveTurnLoop(
        AudioProcessor audio,
        SpeechToTextService stt,
        ITextToSpeechService tts,
        LiveConversationHost conversation,
        TeamsMediaService teamsMedia,
        LiveAudioPipeline livePipeline,
        IOptions<TeamsMediaOptions> options,
        IOptions<AzureSpeechOptions> speech,
        ILogger<LiveTurnLoop> logger)
    {
        _audio = audio;
        _stt = stt;
        _tts = tts;
        _conversation = conversation;
        _teamsMedia = teamsMedia;
        _livePipeline = livePipeline;
        _options = options.Value;
        _speech = speech.Value;
        _logger = logger;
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
            _logger.LogWarning("Live listen needs Azure Speech keys. Leaving the live call so Add AI can speak.");
            return;
        }

        _logger.LogInformation("Live multi-turn listening on the Teams audio socket.");
        await SpeakOpeningAsync(cancellationToken).ConfigureAwait(false);
        if (!_teamsMedia.HasLiveSocket)
        {
            _logger.LogInformation("Live audio socket closed during the opening line; ending the call so feedback can be generated.");
            return;
        }

        await _livePipeline.RunAsync(_teamsMedia, cancellationToken).ConfigureAwait(false);
    }

    private async Task SpeakOpeningAsync(CancellationToken cancellationToken)
    {
        var opening = await _conversation.GetOpeningLineAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(opening))
        {
            _logger.LogWarning("Opening line was empty. The coach will stay quiet until the learner speaks.");
            return;
        }

        var pcm = await _tts.SynthesizePcmAsync(opening, cancellationToken, _conversation.CustomerVoiceName)
            .ConfigureAwait(false);
        if (pcm is not { Length: > 0 })
        {
            _logger.LogWarning("Opening line TTS produced no audio. The coach will stay quiet until the learner speaks.");
            return;
        }

        try
        {
            await _teamsMedia.WaitUntilSendReadyAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Teams audio was not send-ready. Speaking the opening line anyway.");
        }

        if (!_teamsMedia.HasLiveSocket)
        {
            return;
        }

        _logger.LogInformation(
            "Waiting {DelaySeconds}s so the meeting can hear the coach, then speaking the opening line ({Length} chars).",
            OpeningSettleDelay.TotalSeconds,
            opening.Length);
        await Task.Delay(OpeningSettleDelay, cancellationToken).ConfigureAwait(false);
        if (!_teamsMedia.HasLiveSocket)
        {
            return;
        }

        await _teamsMedia.SendPcmAsync(pcm, _options.FrameDurationMilliseconds, cancellationToken)
            .ConfigureAwait(false);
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

            var pcm = await _tts.SynthesizePcmAsync(turn.AiText, cancellationToken, _conversation.CustomerVoiceName)
                .ConfigureAwait(false);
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
