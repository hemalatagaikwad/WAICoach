using System.Threading.Channels;
using Microsoft.Extensions.Options;
using WaiCoach.TeamsLiveMediaWorker.Configuration;
using WaiCoach.TeamsLiveMediaWorker.Models;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

/// <summary>
/// Concurrent live path: Teams PCM → queue → STT → Conversation AI → streaming TTS → outgoing queue → Teams.
/// Incoming media callbacks only enqueue; they never call STT/AI/TTS on the media thread.
/// </summary>
public sealed class LiveAudioPipeline
{
    private const int IncomingQueueCapacity = 250;
    private const int OutgoingQueueCapacity = 500;
    private const int MinUtteranceCharacters = 2;
    private const int TtsTimeoutSeconds = 45;

    private static readonly string[] EndPhrases =
    [
        "end meeting", "end the meeting", "that's all", "thats all",
        "goodbye", "good bye", "finish", "complete the meeting", "hang up"
    ];

    private readonly ISpeechSessionFactory _speechFactory;
    private readonly ITextToSpeechService _tts;
    private readonly ILiveConversation _conversation;
    private readonly TeamsMediaOptions _options;
    private readonly ILogger<LiveAudioPipeline> _logger;
    private readonly Func<Task>? _hangUp;

    public LiveAudioPipeline(
        ISpeechSessionFactory speechFactory,
        ITextToSpeechService tts,
        ILiveConversation conversation,
        IOptions<TeamsMediaOptions> options,
        ILogger<LiveAudioPipeline> logger,
        Func<Task>? hangUp = null)
    {
        _speechFactory = speechFactory;
        _tts = tts;
        _conversation = conversation;
        _options = options.Value;
        _logger = logger;
        _hangUp = hangUp;
    }

    public async Task RunAsync(ITeamsAudioTransport transport, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transport);

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var ct = linked.Token;

        var incoming = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(IncomingQueueCapacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });
        var outgoing = Channel.CreateBounded<PlaybackFrame>(new BoundedChannelOptions(OutgoingQueueCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });
        var transcripts = Channel.CreateBounded<string>(new BoundedChannelOptions(8)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });

        var turnGate = new SemaphoreSlim(1, 1);
        var droppedIncoming = 0;
        var receivedFrames = 0;
        var playbackGeneration = 0;
        var playingSinceUtc = DateTime.MinValue;
        var bargeIn = new BargeInDetector(
            _options.BargeInSustainedSpeechMilliseconds,
            _options.BargeInMaximumSilentGapMilliseconds);
        CancellationTokenSource? ttsCts = null;

        void OnPcm(byte[] pcm)
        {
            if (!IsValidPcm(pcm))
            {
                return;
            }

            if (!incoming.Writer.TryWrite(pcm))
            {
                var dropped = Interlocked.Increment(ref droppedIncoming);
                if (dropped == 1 || dropped % 100 == 0)
                {
                    _logger.LogWarning("Incoming audio queue is full; dropped {Dropped} frames.", dropped);
                }
            }
        }

        var callEnded = 0;

        transport.PcmReceived += OnPcm;

        await using var speech = _speechFactory.Create(16000);
        speech.SpeechRecognizing += text =>
        {
            _logger.LogDebug("STT partial transcript ({Length} chars).", text.Length);
        };
        speech.SpeechRecognized += text =>
        {
            if (!IsMeaningfulUtterance(text))
            {
                return;
            }

            _logger.LogInformation("Final transcript received ({Length} chars).", text.Length);
            if (!transcripts.Writer.TryWrite(text))
            {
                _logger.LogWarning("Transcript queue is full; dropping a final utterance.");
            }
        };
        speech.RecognitionError += details =>
        {
            _logger.LogError("Speech recognition failure: {Details}", details);
        };

        void OnDisconnected()
        {
            if (Interlocked.Exchange(ref callEnded, 1) == 1)
            {
                return;
            }

            _logger.LogInformation("Call disconnected: media socket closed. Flushing speech then stopping the live audio pipeline.");
            try
            {
                speech.CloseInput();
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not close STT input after disconnect.");
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(1500).ConfigureAwait(false);
                }
                catch (Exception)
                {
                }
                finally
                {
                    transcripts.Writer.TryComplete();
                    linked.Cancel();
                }
            });
        }

        transport.Disconnected += OnDisconnected;

        try
        {
            _logger.LogInformation("STT started for the live Teams audio socket.");
            await speech.StartAsync().ConfigureAwait(false);

            var incomingTask = PumpIncomingAsync(incoming.Reader, speech, transport, ct);
            var conversationTask = ProcessTranscriptsAsync(transcripts.Reader, outgoing.Writer, transport, turnGate, ct);
            var outgoingTask = PumpOutgoingAsync(outgoing.Reader, transport, ct);

            _logger.LogInformation(
                "Live audio pipeline is running. The coach stops if the learner talks over it.");

            await Task.WhenAny(incomingTask, conversationTask, outgoingTask, WaitForCancelAsync(ct))
                .ConfigureAwait(false);

            if (Volatile.Read(ref callEnded) == 1)
            {
                transcripts.Writer.TryComplete();
                try
                {
                    await conversationTask.WaitAsync(TimeSpan.FromSeconds(45)).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Waiting for the last learner turn after disconnect ended early.");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Live audio pipeline failed. The worker will keep running.");
        }
        finally
        {
            transport.PcmReceived -= OnPcm;
            transport.Disconnected -= OnDisconnected;
            incoming.Writer.TryComplete();
            transcripts.Writer.TryComplete();
            outgoing.Writer.TryComplete();
            transport.IsPlaying = false;

            try
            {
                speech.CloseInput();
                await speech.StopAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "STT session cleanup failed.");
            }

            _logger.LogInformation(
                "Live audio pipeline stopped. incomingFrames={Frames} droppedIncoming={Dropped}",
                receivedFrames,
                Volatile.Read(ref droppedIncoming));
        }

        async Task PumpIncomingAsync(
            ChannelReader<byte[]> reader,
            ISpeechSession session,
            ITeamsAudioTransport audio,
            CancellationToken token)
        {
            try
            {
                await foreach (var pcm in reader.ReadAllAsync(token).ConfigureAwait(false))
                {
                    var count = Interlocked.Increment(ref receivedFrames);
                    if (count == 1 || count % 250 == 0)
                    {
                        _logger.LogInformation(
                            "Audio received from Teams. frames={Frames} lastBytes={Bytes}",
                            count,
                            pcm.Length);
                    }

                    if (audio.IsPlaying)
                    {
                        TryBargeIn(pcm, audio);
                        continue;
                    }

                    bargeIn.Reset();
                    try
                    {
                        session.WritePcm(pcm);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Could not write a PCM frame to STT (malformed or closed session).");
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
        }

        async Task ProcessTranscriptsAsync(
            ChannelReader<string> reader,
            ChannelWriter<PlaybackFrame> writer,
            ITeamsAudioTransport audio,
            SemaphoreSlim gate,
            CancellationToken token)
        {
            try
            {
                await foreach (var transcript in reader.ReadAllAsync(token).ConfigureAwait(false))
                {
                    await gate.WaitAsync(token).ConfigureAwait(false);
                    try
                    {
                        await HandleTurnAsync(transcript, writer, audio, token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Conversation turn failed. Listening continues.");
                    }
                    finally
                    {
                        gate.Release();
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                while (reader.TryRead(out var leftover))
                {
                    try
                    {
                        await PersistTurnAsync(leftover).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Could not persist the last learner turn after disconnect.");
                    }
                }
            }
        }

        async Task PersistTurnAsync(string transcript)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(
                Math.Clamp(_options.RequestTimeoutSeconds, 15, 180)));
            await _conversation.ReplyToTranscriptAsync(transcript, timeout.Token).ConfigureAwait(false);
        }

        async Task HandleTurnAsync(
            string transcript,
            ChannelWriter<PlaybackFrame> writer,
            ITeamsAudioTransport audio,
            CancellationToken token)
        {
            if (IsEndPhrase(transcript))
            {
                _logger.LogInformation(
                    "Learner said an end phrase ({Transcript}); ending the live call so feedback can be generated.",
                    transcript);
                if (Interlocked.Exchange(ref callEnded, 1) == 0)
                {
                    transcripts.Writer.TryComplete();
                    try
                    {
                        if (_hangUp is not null)
                        {
                            await _hangUp().ConfigureAwait(false);
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Hang-up after the learner end phrase failed.");
                    }

                    linked.Cancel();
                }

                return;
            }

            _logger.LogInformation("AI request started for session {SessionId}.", _conversation.SessionId);
            ConversationTurnResult? turn;
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(
                    Math.Clamp(_options.RequestTimeoutSeconds, 15, 180)));
                turn = await _conversation.ReplyToTranscriptAsync(transcript, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                _logger.LogError("Azure OpenAI / conversation request timed out.");
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Azure OpenAI / conversation request failed.");
                return;
            }

            if (turn is null || string.IsNullOrWhiteSpace(turn.AiText))
            {
                _logger.LogInformation("AI request completed with no spoken reply.");
                return;
            }

            if (Volatile.Read(ref callEnded) == 1)
            {
                _logger.LogInformation("Skipping TTS after disconnect so the learner turn can still be saved for feedback.");
                return;
            }

            _logger.LogInformation(
                "AI request completed for session {SessionId} ({Length} chars).",
                turn.SessionId,
                turn.AiText.Length);

            try
            {
                await audio.WaitUntilSendReadyAsync(token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Audio socket was not send-ready before TTS. Sending anyway.");
            }

            var assembler = new PcmFrameAssembler(FrameBytes());
            var generation = Volatile.Read(ref playbackGeneration);
            using var turnTts = CancellationTokenSource.CreateLinkedTokenSource(token);
            turnTts.CancelAfter(TimeSpan.FromSeconds(TtsTimeoutSeconds));
            ttsCts = turnTts;
            bargeIn.Reset();
            playingSinceUtc = DateTime.UtcNow;
            audio.IsPlaying = true;
            try
            {
                _logger.LogInformation("TTS started.");

                await _tts.SynthesizeStreamingAsync(
                    turn.AiText,
                    chunk =>
                    {
                        if (generation != Volatile.Read(ref playbackGeneration))
                        {
                            return;
                        }

                        foreach (var frame in assembler.Push(chunk))
                        {
                            var item = new PlaybackFrame(generation, frame);
                            if (!writer.TryWrite(item))
                            {
                                writer.WriteAsync(item, token).AsTask().GetAwaiter().GetResult();
                            }
                        }
                    },
                    turnTts.Token,
                    _conversation.CustomerVoiceName).ConfigureAwait(false);

                if (generation == Volatile.Read(ref playbackGeneration))
                {
                    var tail = assembler.Flush(padWithSilence: true);
                    if (tail is { Length: > 0 })
                    {
                        await writer.WriteAsync(new PlaybackFrame(generation, tail), token).ConfigureAwait(false);
                    }

                    await WaitForOutgoingDrainAsync(writer, token).ConfigureAwait(false);
                    _logger.LogInformation("TTS completed.");
                }
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                if (generation != Volatile.Read(ref playbackGeneration))
                {
                    _logger.LogInformation("TTS stopped because the learner started speaking.");
                }
                else
                {
                    _logger.LogError("TTS timed out.");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "TTS failure.");
            }
            finally
            {
                if (ReferenceEquals(ttsCts, turnTts))
                {
                    ttsCts = null;
                }

                audio.IsPlaying = false;
            }
        }

        void TryBargeIn(byte[] pcm, ITeamsAudioTransport audio)
        {
            var now = DateTime.UtcNow;
            if ((now - playingSinceUtc).TotalMilliseconds
                < Math.Clamp(_options.BargeInInitialGraceMilliseconds, 0, 2000))
            {
                return;
            }

            var hasVoice = HasVoiceEnergy(
                pcm,
                Math.Clamp(_options.BargeInVoiceRmsThreshold, 200, 10000));
            if (!bargeIn.AddFrame(hasVoice, now))
            {
                return;
            }

            bargeIn.Reset();
            Interlocked.Increment(ref playbackGeneration);
            audio.IsPlaying = false;
            try
            {
                ttsCts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            _logger.LogInformation(
                "Sustained participant speech interrupted the coach; stopping TTS so listening can continue.");
        }

        async Task PumpOutgoingAsync(
            ChannelReader<PlaybackFrame> reader,
            ITeamsAudioTransport audio,
            CancellationToken token)
        {
            var frameMs = Math.Max(10, _options.FrameDurationMilliseconds);
            var sent = 0;
            long timestamp = DateTime.UtcNow.Ticks;

            try
            {
                await audio.WaitUntilSendReadyAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Timed out waiting for the Teams audio socket to become send-ready. Will still attempt to send.");
            }

            try
            {
                using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(frameMs));
                while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                {
                    if (!reader.TryRead(out var item))
                    {
                        continue;
                    }

                    if (item.Generation != Volatile.Read(ref playbackGeneration))
                    {
                        continue;
                    }

                    if (!audio.TrySendFrame(item.Pcm, timestamp))
                    {
                        _logger.LogWarning("Could not send an audio frame to Teams (socket disconnected or invalid format).");
                        continue;
                    }

                    timestamp += frameMs * 10_000L;
                    sent++;
                    if (sent == 1 || sent % 50 == 0)
                    {
                        _logger.LogInformation("Audio sent to Teams. frames={Frames}", sent);
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
        }
    }

    private int FrameBytes()
    {
        var frameMs = Math.Max(10, _options.FrameDurationMilliseconds);
        return 16000 * 2 * frameMs / 1000;
    }

    private static bool IsValidPcm(byte[]? pcm)
        => pcm is { Length: > 0 } && pcm.Length % 2 == 0;

    private static bool IsMeaningfulUtterance(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        if (trimmed.Length < MinUtteranceCharacters)
        {
            return false;
        }

        return trimmed.Any(char.IsLetterOrDigit);
    }

    /// <summary>
    /// Same spoken hang-up phrases as Call learner (<c>MeetingVoiceCallService</c>).
    /// </summary>
    internal static bool IsEndPhrase(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var value = text.Trim().ToLowerInvariant();
        return EndPhrases.Any(p => value.Contains(p, StringComparison.Ordinal));
    }

    internal static bool HasVoiceEnergy(byte[] pcm, double rmsThreshold = 1400)
    {
        if (pcm.Length < 4 || pcm.Length % 2 != 0)
        {
            return false;
        }

        var samples = pcm.Length / 2;
        double sumSquares = 0;
        for (var i = 0; i < samples; i++)
        {
            var sample = BitConverter.ToInt16(pcm, i * 2);
            sumSquares += sample * (double)sample;
        }

        return Math.Sqrt(sumSquares / samples) >= rmsThreshold;
    }

    private static async Task WaitForOutgoingDrainAsync(ChannelWriter<PlaybackFrame> writer, CancellationToken token)
    {
        // ChannelWriter has no Count. Brief pause so the send pump can drain recently queued frames.
        await Task.Delay(40, token).ConfigureAwait(false);
        _ = writer;
    }

    private static async Task WaitForCancelAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(Timeout.Infinite, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private readonly record struct PlaybackFrame(int Generation, byte[] Pcm);
}
