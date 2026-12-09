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

    // Interview pauses: a learner may stop to think. Speech stays one answer until this much silence,
    // and fragments that arrive within the merge window still join the same answer.
    private const int InterviewSilenceTimeoutMs = 2500;
    private const int InterviewFragmentWindowMs = 600;

    private static readonly string[] EndPhrases =
    [
        "end meeting", "end the meeting", "that's all", "thats all",
        "goodbye", "good bye", "finish", "complete the meeting", "hang up"
    ];

    // Ends the call only when the whole utterance is this phrase. "good by" appears inside normal
    // sentences ("this looks good by the way"), so matching it anywhere would end meetings early.
    private static readonly string[] WholeUtteranceEndPhrases = ["good by"];

    private static readonly string[] PoliteWords =
    [
        "ok", "okay", "alright", "so", "yes", "yeah", "thank you", "thanks", "um", "uh"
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

    public async Task RunAsync(
        ITeamsAudioTransport transport,
        CancellationToken cancellationToken,
        Func<CancellationToken, Task<string?>>? readOpeningLine = null)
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
        var checkIn = CreateMeetingCheckIn();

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

        // Interviews wait longer for a pause so a short silence is not treated as a finished answer.
        // Role-play meetings keep the configured silence timeout.
        var interviewSilenceMs = _conversation.IsInterview ? InterviewSilenceTimeoutMs : (int?)null;
        await using var speech = _speechFactory.Create(16000, interviewSilenceMs);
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

        var openingTask = Task.CompletedTask;
        var checkInTask = Task.CompletedTask;
        try
        {
            _logger.LogInformation("STT started for the live Teams audio socket.");
            await speech.StartAsync().ConfigureAwait(false);

            var incomingTask = PumpIncomingAsync(incoming.Reader, speech, transport, ct);
            var conversationTask = ProcessTranscriptsAsync(transcripts.Reader, outgoing.Writer, transport, turnGate, ct);
            var outgoingTask = PumpOutgoingAsync(outgoing.Reader, transport, ct);
            openingTask = SpeakOpeningAsync(outgoing.Writer, transport, turnGate, ct);
            if (checkIn is not null)
            {
                checkInTask = RunCheckInLoopAsync(checkIn, outgoing.Writer, transport, turnGate, ct);
            }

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
                linked.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            try
            {
                await openingTask.ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Opening line task ended after the pipeline stopped.");
            }

            try
            {
                await checkInTask.ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Scheduled check-in task ended after the pipeline stopped.");
            }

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
                if (_conversation.IsInterview)
                {
                    await ReadInterviewTurnsAsync(reader, writer, audio, gate, token).ConfigureAwait(false);
                    return;
                }

                await foreach (var transcript in reader.ReadAllAsync(token).ConfigureAwait(false))
                {
                    await gate.WaitAsync(token).ConfigureAwait(false);
                    try
                    {
                        if (checkIn is { } pendingCheckIn && pendingCheckIn.IsAwaitingAnswer)
                        {
                            await HandleCheckInAnswerAsync(pendingCheckIn, transcript, writer, audio, token)
                                .ConfigureAwait(false);
                        }
                        else
                        {
                            await HandleTurnAsync(transcript, writer, audio, token).ConfigureAwait(false);
                        }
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

        /// <summary>
        /// Interview only. Speech fragments that arrive within the merge window are one answer,
        /// so a short pause does not make the coach ask the next question.
        /// </summary>
        async Task ReadInterviewTurnsAsync(
            ChannelReader<string> reader,
            ChannelWriter<PlaybackFrame> writer,
            ITeamsAudioTransport audio,
            SemaphoreSlim gate,
            CancellationToken token)
        {
            Task<bool>? waiting = null;
            var pending = new System.Text.StringBuilder();

            async Task<bool> WaitForTranscriptAsync(TimeSpan? limit)
            {
                waiting ??= reader.WaitToReadAsync(token).AsTask();
                if (limit is null)
                {
                    var ready = await waiting.ConfigureAwait(false);
                    waiting = null;
                    return ready;
                }

                var finished = await Task.WhenAny(waiting, Task.Delay(limit.Value, token)).ConfigureAwait(false);
                if (finished != waiting)
                {
                    return false;
                }

                var available = await waiting.ConfigureAwait(false);
                waiting = null;
                return available;
            }

            void AppendAvailable()
            {
                while (reader.TryRead(out var piece))
                {
                    if (pending.Length > 0)
                    {
                        pending.Append(' ');
                    }

                    pending.Append(piece.Trim());
                }
            }

            while (await WaitForTranscriptAsync(null).ConfigureAwait(false))
            {
                AppendAvailable();
                while (await WaitForTranscriptAsync(TimeSpan.FromMilliseconds(InterviewFragmentWindowMs)).ConfigureAwait(false))
                {
                    AppendAvailable();
                }

                var transcript = pending.ToString();
                pending.Clear();
                if (transcript.Length == 0)
                {
                    continue;
                }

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

        async Task PersistTurnAsync(string transcript)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(
                Math.Clamp(_options.RequestTimeoutSeconds, 15, 180)));
            await _conversation.ReplyToTranscriptAsync(transcript, timeout.Token).ConfigureAwait(false);
        }

        async Task EndCallAsync()
        {
            if (Interlocked.Exchange(ref callEnded, 1) != 0)
            {
                return;
            }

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
                _logger.LogWarning(ex, "Hang-up at the end of the live call failed.");
            }

            linked.Cancel();
        }

        async Task HandleTurnAsync(
            string transcript,
            ChannelWriter<PlaybackFrame> writer,
            ITeamsAudioTransport audio,
            CancellationToken token)
        {
            // Interviews only hang up when the whole answer is a goodbye, so "finished" or
            // "that's all I know about caching" inside an answer does not end the call.
            var endsCall = _conversation.IsInterview
                ? IsWholeEndPhrase(transcript)
                : IsEndPhrase(transcript);
            if (endsCall)
            {
                _logger.LogInformation(
                    "Learner said an end phrase ({Transcript}); ending the live call so feedback can be generated.",
                    transcript);
                await EndCallAsync().ConfigureAwait(false);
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

            await SpeakTextAsync(turn.AiText, writer, audio, token).ConfigureAwait(false);

            // Interview only: the closing line has been spoken, so the call ends here.
            if (turn.EndsInterview && _conversation.IsInterview)
            {
                _logger.LogInformation("Interview finished; ending the live call after the closing line.");
                await EndCallAsync().ConfigureAwait(false);
            }
        }

        async Task HandleCheckInAnswerAsync(
            MeetingCheckIn checkInState,
            string transcript,
            ChannelWriter<PlaybackFrame> writer,
            ITeamsAudioTransport audio,
            CancellationToken token)
        {
            switch (checkInState.Answer(transcript, DateTime.UtcNow))
            {
                case CheckInAnswer.Continue:
                    _logger.LogInformation(
                        "Learner chose to continue after the scheduled end (extension {Count} of {Max}).",
                        checkInState.ExtensionsGranted,
                        _options.MeetingCheckInMaxExtensions);
                    await SpeakTextAsync(CheckInPrompts.Extended(CheckInExtensionMinutes), writer, audio, token)
                        .ConfigureAwait(false);
                    return;

                case CheckInAnswer.Unclear:
                    _logger.LogInformation("Check-in answer was not a clear yes or no; asking once more.");
                    await AskCheckInAsync(checkInState, writer, audio, token, repeat: true).ConfigureAwait(false);
                    return;

                default:
                    _logger.LogInformation("Learner chose to end after the scheduled time; ending the live call.");
                    await SpeakAndEndAsync(CheckInPrompts.Goodbye, writer, audio, token).ConfigureAwait(false);
                    return;
            }
        }

        async Task AskCheckInAsync(
            MeetingCheckIn checkInState,
            ChannelWriter<PlaybackFrame> writer,
            ITeamsAudioTransport audio,
            CancellationToken token,
            bool repeat)
        {
            var prompt = repeat
                ? CheckInPrompts.AskAgain(CheckInExtensionMinutes)
                : CheckInPrompts.Ask(CheckInExtensionMinutes);
            if (!repeat)
            {
                _logger.LogInformation("Scheduled meeting time has passed; asking the learner whether to continue.");
            }

            await SpeakTextAsync(prompt, writer, audio, token).ConfigureAwait(false);
            // The answer window starts once the question has been spoken, and before the turn lock is released.
            checkInState.MarkAsked(DateTime.UtcNow);
        }

        async Task SpeakAndEndAsync(
            string text,
            ChannelWriter<PlaybackFrame> writer,
            ITeamsAudioTransport audio,
            CancellationToken token)
        {
            var frames = await SpeakTextAsync(text, writer, audio, token).ConfigureAwait(false);

            // Give the queued closing line time to reach Teams before the call is hung up.
            var frameMs = Math.Max(10, _options.FrameDurationMilliseconds);
            await Task.Delay(TimeSpan.FromMilliseconds(frames * frameMs + 1000), token).ConfigureAwait(false);
            await EndCallAsync().ConfigureAwait(false);
        }

        async Task RunCheckInLoopAsync(
            MeetingCheckIn checkInState,
            ChannelWriter<PlaybackFrame> writer,
            ITeamsAudioTransport audio,
            SemaphoreSlim gate,
            CancellationToken token)
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            try
            {
                while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                {
                    if (checkInState.Tick(DateTime.UtcNow) == CheckInAction.None)
                    {
                        continue;
                    }

                    // Take the same turn lock as learner replies, so the question never talks over the coach.
                    await gate.WaitAsync(token).ConfigureAwait(false);
                    try
                    {
                        if (Volatile.Read(ref callEnded) == 1)
                        {
                            return;
                        }

                        // Check again under the lock, because a learner turn may have just finished.
                        switch (checkInState.Tick(DateTime.UtcNow))
                        {
                            case CheckInAction.AskToContinue:
                                await AskCheckInAsync(checkInState, writer, audio, token, repeat: false)
                                    .ConfigureAwait(false);
                                break;

                            case CheckInAction.EndForTimeLimit:
                                _logger.LogInformation("All check-in extensions were used; ending the live call.");
                                await SpeakAndEndAsync(CheckInPrompts.TimeLimit, writer, audio, token)
                                    .ConfigureAwait(false);
                                return;

                            case CheckInAction.EndNoAnswer:
                                _logger.LogInformation("No answer to the check-in question; ending the live call.");
                                await SpeakAndEndAsync(CheckInPrompts.NoAnswer, writer, audio, token)
                                    .ConfigureAwait(false);
                                return;
                        }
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

        async Task SpeakOpeningAsync(
            ChannelWriter<PlaybackFrame> writer,
            ITeamsAudioTransport audio,
            SemaphoreSlim gate,
            CancellationToken token)
        {
            if (readOpeningLine is null)
            {
                return;
            }

            try
            {
                await gate.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    if (Volatile.Read(ref callEnded) == 1)
                    {
                        return;
                    }

                    var opening = await readOpeningLine(token).ConfigureAwait(false);
                    if (string.IsNullOrWhiteSpace(opening))
                    {
                        _logger.LogInformation("No opening line is saved for this session. Listening for the learner.");
                        return;
                    }

                    _logger.LogInformation(
                        "Speaking opening line on the live Teams audio socket ({Length} chars).",
                        opening.Length);
                    await SpeakTextAsync(opening, writer, audio, token).ConfigureAwait(false);
                }
                finally
                {
                    gate.Release();
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Opening line failed. Listening continues.");
            }
        }

        async Task<int> SpeakTextAsync(
            string text,
            ChannelWriter<PlaybackFrame> writer,
            ITeamsAudioTransport audio,
            CancellationToken token)
        {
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
            var queuedFrames = 0;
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
                    text,
                    chunk =>
                    {
                        if (generation != Volatile.Read(ref playbackGeneration))
                        {
                            return;
                        }

                        foreach (var frame in assembler.Push(chunk))
                        {
                            var item = new PlaybackFrame(generation, frame);
                            queuedFrames++;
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
                        queuedFrames++;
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

                if (generation == Volatile.Read(ref playbackGeneration))
                {
                    audio.IsPlaying = false;
                }
            }

            return queuedFrames;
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
            var silence = new byte[FrameBytes()];
            var sentSpeech = 0;
            var sentSilence = 0;
            var sendFailures = 0;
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
                    byte[]? frame = null;
                    while (reader.TryRead(out var item))
                    {
                        if (item.Generation != Volatile.Read(ref playbackGeneration))
                        {
                            continue;
                        }

                        frame = item.Pcm;
                        break;
                    }

                    // An idle send direction is reported by Teams as an audio-socket stall
                    // and the next sentence is then heard many seconds late. Silence keeps
                    // the clock moving until the next spoken frame is ready.
                    var payload = frame ?? silence;
                    var sent = audio.TrySendFrame(payload, timestamp);
                    timestamp += frameMs * 10_000L;
                    if (!sent)
                    {
                        var failures = ++sendFailures;
                        if (failures == 1 || failures % 100 == 0)
                        {
                            _logger.LogWarning("Could not send an audio frame to Teams (socket disconnected or invalid format).");
                        }

                        continue;
                    }

                    if (frame is null)
                    {
                        var quiet = ++sentSilence;
                        if (quiet == 1)
                        {
                            _logger.LogInformation("Sending silence on the Teams audio socket so replies are not delayed by a send stall.");
                        }

                        continue;
                    }

                    sentSpeech++;
                    if (sentSpeech == 1 || sentSpeech % 50 == 0)
                    {
                        _logger.LogInformation("Audio sent to Teams. frames={Frames}", sentSpeech);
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

    private int CheckInExtensionMinutes => Math.Clamp(_options.MeetingCheckInExtensionMinutes, 1, 30);

    /// <summary>
    /// Role-play meetings only, and only when the API gave a scheduled end time.
    /// Interviews and older callers without an end time keep the existing behaviour.
    /// </summary>
    private MeetingCheckIn? CreateMeetingCheckIn()
    {
        if (!_options.MeetingCheckInEnabled
            || _conversation.IsInterview
            || _conversation.ScheduledEndUtc is not { } scheduledEnd)
        {
            return null;
        }

        _logger.LogInformation(
            "Meeting check-in armed. The coach will ask to continue at {ScheduledEndUtc:O} UTC.",
            scheduledEnd);
        return new MeetingCheckIn(
            scheduledEnd,
            TimeSpan.FromMinutes(CheckInExtensionMinutes),
            Math.Clamp(_options.MeetingCheckInMaxExtensions, 0, 12),
            TimeSpan.FromSeconds(Math.Clamp(_options.MeetingCheckInAnswerTimeoutSeconds, 15, 120)));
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
        if (EndPhrases.Any(p => value.Contains(p, StringComparison.Ordinal)))
        {
            return true;
        }

        var whole = NormalizeUtterance(value);
        return WholeUtteranceEndPhrases.Any(p => string.Equals(whole, p, StringComparison.Ordinal));
    }

    private static string NormalizeUtterance(string value)
        => string.Join(
            ' ',
            value.Replace(',', ' ').Trim(' ', '.', '!', '?').Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    /// Interview hang-up check: the utterance must be only an end phrase, optionally wrapped in
    /// polite filler such as "okay" or "thank you" (for example "okay, goodbye" or "that's all, thanks").
    /// </summary>
    internal static bool IsWholeEndPhrase(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var value = NormalizeUtterance(text.Trim().ToLowerInvariant());
        var stripped = true;
        while (stripped && value.Length > 0)
        {
            stripped = false;
            foreach (var word in PoliteWords)
            {
                if (value.StartsWith(word + " ", StringComparison.Ordinal))
                {
                    value = value[(word.Length + 1)..].Trim(' ', '.', '!', '?', ',');
                    stripped = true;
                }
                else if (value.EndsWith(" " + word, StringComparison.Ordinal))
                {
                    value = value[..^(word.Length + 1)].Trim(' ', '.', '!', '?', ',');
                    stripped = true;
                }
            }
        }

        return EndPhrases.Concat(WholeUtteranceEndPhrases)
            .Any(p => string.Equals(value, p, StringComparison.Ordinal));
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
