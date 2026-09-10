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

    private readonly ISpeechSessionFactory _speechFactory;
    private readonly ITextToSpeechService _tts;
    private readonly ILiveConversation _conversation;
    private readonly TeamsMediaOptions _options;
    private readonly ILogger<LiveAudioPipeline> _logger;

    public LiveAudioPipeline(
        ISpeechSessionFactory speechFactory,
        ITextToSpeechService tts,
        ILiveConversation conversation,
        IOptions<TeamsMediaOptions> options,
        ILogger<LiveAudioPipeline> logger)
    {
        _speechFactory = speechFactory;
        _tts = tts;
        _conversation = conversation;
        _options = options.Value;
        _logger = logger;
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
        var outgoing = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(OutgoingQueueCapacity)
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

        void OnDisconnected()
        {
            _logger.LogInformation("Call disconnected: media socket closed. Stopping the live audio pipeline.");
            linked.Cancel();
        }

        transport.PcmReceived += OnPcm;
        transport.Disconnected += OnDisconnected;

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

        try
        {
            _logger.LogInformation("STT started for the live Teams audio socket.");
            await speech.StartAsync().ConfigureAwait(false);

            var incomingTask = PumpIncomingAsync(incoming.Reader, speech, transport, ct);
            var conversationTask = ProcessTranscriptsAsync(transcripts.Reader, outgoing.Writer, transport, turnGate, ct);
            var outgoingTask = PumpOutgoingAsync(outgoing.Reader, transport, ct);

            _logger.LogInformation(
                "Live audio pipeline is running. Barge-in is not enabled (TTS echo would be transcribed without AEC).");

            await Task.WhenAny(incomingTask, conversationTask, outgoingTask, WaitForCancelAsync(ct))
                .ConfigureAwait(false);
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
                        continue;
                    }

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
            ChannelWriter<byte[]> writer,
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
            }
        }

        async Task HandleTurnAsync(
            string transcript,
            ChannelWriter<byte[]> writer,
            ITeamsAudioTransport audio,
            CancellationToken token)
        {
            _logger.LogInformation("AI request started for session {SessionId}.", _conversation.SessionId);
            ConversationTurnResult? turn;
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(_options.RequestTimeoutSeconds, 15, 180)));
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
            audio.IsPlaying = true;
            try
            {
                _logger.LogInformation("TTS started.");
                using var ttsTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                ttsTimeout.CancelAfter(TimeSpan.FromSeconds(TtsTimeoutSeconds));

                await _tts.SynthesizeStreamingAsync(
                    turn.AiText,
                    chunk =>
                    {
                        foreach (var frame in assembler.Push(chunk))
                        {
                            if (!writer.TryWrite(frame))
                            {
                                writer.WriteAsync(frame, token).AsTask().GetAwaiter().GetResult();
                            }
                        }
                    },
                    ttsTimeout.Token).ConfigureAwait(false);

                var tail = assembler.Flush(padWithSilence: true);
                if (tail is { Length: > 0 })
                {
                    await writer.WriteAsync(tail, token).ConfigureAwait(false);
                }

                await WaitForOutgoingDrainAsync(writer, token).ConfigureAwait(false);
                _logger.LogInformation("TTS completed.");
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                _logger.LogError("TTS timed out.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "TTS failure.");
            }
            finally
            {
                audio.IsPlaying = false;
            }
        }

        async Task PumpOutgoingAsync(
            ChannelReader<byte[]> reader,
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
                    if (!reader.TryRead(out var frame))
                    {
                        continue;
                    }

                    if (!audio.TrySendFrame(frame, timestamp))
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

    private static async Task WaitForOutgoingDrainAsync(ChannelWriter<byte[]> writer, CancellationToken token)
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
}
