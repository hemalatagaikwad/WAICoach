using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WaiCoach.TeamsLiveMediaWorker.Configuration;
using WaiCoach.TeamsLiveMediaWorker.Models;
using WaiCoach.TeamsLiveMediaWorker.Services;

namespace WaiCoach.TeamsLiveMediaWorker.Tests;

public sealed class LiveAudioPipelineTests
{
    [Fact]
    public async Task IncomingAudio_IsPassedToSpeechSession()
    {
        var speech = new FakeSpeechSession();
        var transport = new FakeTeamsAudioTransport();
        var pipeline = CreatePipeline(speech, new FakeConversation(), new FakeTts());
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var running = pipeline.RunAsync(transport, cts.Token);

        await WaitUntilAsync(() => speech.Started, cts.Token);
        var frame = new byte[PcmFrameAssembler.Pcm16KMono20MsBytes];
        transport.RaisePcm(frame);
        await WaitUntilAsync(() => speech.Written.Count > 0, cts.Token);

        Assert.True(speech.Started);
        Assert.Equal(frame.Length, speech.Written[0].Length);

        cts.Cancel();
        await running;
    }

    [Fact]
    public async Task FinalTranscript_TriggersAiThenTtsThenSendToTeams()
    {
        var speech = new FakeSpeechSession();
        var conversation = new FakeConversation();
        var tts = new FakeTts();
        var transport = new FakeTeamsAudioTransport();
        var pipeline = CreatePipeline(speech, conversation, tts);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var running = pipeline.RunAsync(transport, cts.Token);

        await WaitUntilAsync(() => speech.Started, cts.Token);
        speech.RaiseFinal("Let's start the kickoff.");
        await WaitUntilAsync(() => conversation.Calls >= 1 && tts.Calls >= 1, cts.Token);

        Assert.Equal("Let's start the kickoff.", conversation.LastTranscript);
        Assert.Equal(1, conversation.Calls);
        Assert.Equal(1, tts.Calls);
        Assert.Equal(conversation.Reply, tts.LastText);
        Assert.NotEmpty(transport.Sent);

        cts.Cancel();
        await running;
    }

    [Fact]
    public async Task ConcurrentFinals_DoNotRunAiInParallel()
    {
        var speech = new FakeSpeechSession();
        var conversation = new FakeConversation { Delay = TimeSpan.FromMilliseconds(250) };
        var transport = new FakeTeamsAudioTransport();
        var pipeline = CreatePipeline(speech, conversation, new FakeTts());
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var running = pipeline.RunAsync(transport, cts.Token);

        await WaitUntilAsync(() => speech.Started, cts.Token);
        speech.RaiseFinal("First utterance from the learner.");
        speech.RaiseFinal("Second utterance from the learner.");
        await WaitUntilAsync(() => conversation.Calls >= 2, cts.Token);

        Assert.Equal(1, conversation.MaxConcurrent);

        cts.Cancel();
        await running;
    }

    [Fact]
    public async Task Disconnect_StopsPipelineAndCleansUpSpeech()
    {
        var speech = new FakeSpeechSession();
        var transport = new FakeTeamsAudioTransport();
        var pipeline = CreatePipeline(speech, new FakeConversation(), new FakeTts());
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var running = pipeline.RunAsync(transport, cts.Token);

        await WaitUntilAsync(() => speech.Started, cts.Token);
        transport.Detach();
        await running.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(speech.Stopped || speech.Disposed);
        Assert.False(transport.IsConnected);
    }

    [Fact]
    public async Task MalformedAudio_IsNotWrittenToSpeech()
    {
        var speech = new FakeSpeechSession();
        var transport = new FakeTeamsAudioTransport();
        var pipeline = CreatePipeline(speech, new FakeConversation(), new FakeTts());
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var running = pipeline.RunAsync(transport, cts.Token);

        await WaitUntilAsync(() => speech.Started, cts.Token);
        transport.RaisePcm([1]);
        transport.RaisePcm([]);
        await Task.Delay(100);
        Assert.Empty(speech.Written);

        cts.Cancel();
        await running;
    }

    [Fact]
    public void SilencePcm_IsNotTreatedAsVoice()
    {
        Assert.False(LiveAudioPipeline.HasVoiceEnergy(new byte[PcmFrameAssembler.Pcm16KMono20MsBytes]));
    }

    [Fact]
    public void LoudPcm_IsTreatedAsVoice()
    {
        Assert.True(LiveAudioPipeline.HasVoiceEnergy(LoudPcmFrame()));
    }

    [Theory]
    [InlineData("goodbye")]
    [InlineData("Good bye.")]
    [InlineData("good by")]
    [InlineData("that's all")]
    [InlineData("end the meeting")]
    public void EndPhrase_MatchesCallLearnerHangUp(string text)
    {
        Assert.True(LiveAudioPipeline.IsEndPhrase(text));
    }

    [Fact]
    public void NormalUtterance_IsNotEndPhrase()
    {
        Assert.False(LiveAudioPipeline.IsEndPhrase("Let's start the kickoff."));
    }

    [Theory]
    [InlineData("this looks good by the way")]
    [InlineData("it's good by default")]
    [InlineData("good by the end of the week we will ship it")]
    public void GoodBy_InsideSentence_DoesNotEndCall(string text)
    {
        Assert.False(LiveAudioPipeline.IsEndPhrase(text));
    }

    [Theory]
    [InlineData("goodbye")]
    [InlineData("okay, goodbye")]
    [InlineData("Thank you, goodbye.")]
    [InlineData("that's all, thanks")]
    [InlineData("finish")]
    public void WholeEndPhrase_EndsInterview(string text)
    {
        Assert.True(LiveAudioPipeline.IsWholeEndPhrase(text));
    }

    [Theory]
    [InlineData("I finished the request pipeline in middleware.")]
    [InlineData("The middleware finishes the request before the response is sent.")]
    [InlineData("That's all I know about caching, so I would use Redis.")]
    [InlineData("I would say goodbye to the old endpoint and version the new one.")]
    public void AnswerContainingEndWord_DoesNotEndInterview(string text)
    {
        Assert.False(LiveAudioPipeline.IsWholeEndPhrase(text));
    }

    [Fact]
    public async Task InterviewClosingLine_HangsUpAfterSpeaking()
    {
        var speech = new FakeSpeechSession();
        var conversation = new FakeConversation
        {
            IsInterview = true,
            Reply = "Thank you, that's all the questions I have for today. Goodbye.",
            ReplyEndsInterview = true,
        };
        var transport = new FakeTeamsAudioTransport();
        var hungUp = 0;
        var pipeline = CreatePipeline(
            speech,
            conversation,
            new FakeTts(),
            hangUp: () =>
            {
                Interlocked.Exchange(ref hungUp, 1);
                transport.Detach();
                return Task.CompletedTask;
            });
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var running = pipeline.RunAsync(transport, cts.Token);

        await WaitUntilAsync(() => speech.Started, cts.Token);
        speech.RaiseFinal("Here is my answer about index design and query plans.");
        await running.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(1, conversation.Calls);
        Assert.Equal(1, hungUp);
    }

    [Fact]
    public async Task EndPhrase_HangsUpWithoutCallingAi()
    {
        var speech = new FakeSpeechSession();
        var conversation = new FakeConversation();
        var transport = new FakeTeamsAudioTransport();
        var hungUp = 0;
        var pipeline = CreatePipeline(
            speech,
            conversation,
            new FakeTts(),
            hangUp: () =>
            {
                Interlocked.Exchange(ref hungUp, 1);
                transport.Detach();
                return Task.CompletedTask;
            });
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var running = pipeline.RunAsync(transport, cts.Token);

        await WaitUntilAsync(() => speech.Started, cts.Token);
        speech.RaiseFinal("goodbye");
        await running.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, hungUp);
        Assert.Equal(0, conversation.Calls);
    }

    [Fact]
    public async Task CheckIn_AfterScheduledEnd_AsksWhetherToContinue()
    {
        var speech = new FakeSpeechSession();
        var tts = new FakeTts();
        var transport = new FakeTeamsAudioTransport();
        var conversation = new FakeConversation { ScheduledEndUtc = DateTime.UtcNow.AddSeconds(-1) };
        var pipeline = CreatePipeline(speech, conversation, tts);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var running = pipeline.RunAsync(transport, cts.Token);

        await WaitUntilAsync(() => tts.LastText?.Contains("Would you like to continue") == true, cts.Token);
        Assert.Equal(0, conversation.Calls);

        cts.Cancel();
        await running;
    }

    [Fact]
    public async Task CheckIn_LearnerSaysYes_ExtendsWithoutSendingToAi()
    {
        var speech = new FakeSpeechSession();
        var tts = new FakeTts();
        var transport = new FakeTeamsAudioTransport();
        var conversation = new FakeConversation { ScheduledEndUtc = DateTime.UtcNow.AddSeconds(-1) };
        var pipeline = CreatePipeline(speech, conversation, tts);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var running = pipeline.RunAsync(transport, cts.Token);

        await WaitUntilAsync(() => speech.Started, cts.Token);
        await WaitUntilAsync(() => tts.LastText?.Contains("Would you like to continue") == true, cts.Token);
        speech.RaiseFinal("Yes, let's keep going.");
        await WaitUntilAsync(() => tts.LastText?.StartsWith("Great, we will continue", StringComparison.Ordinal) == true, cts.Token);

        Assert.Equal(0, conversation.Calls);

        cts.Cancel();
        await running;
    }

    [Fact]
    public async Task CheckIn_LearnerSaysNo_SpeaksGoodbyeAndHangsUp()
    {
        var speech = new FakeSpeechSession();
        var tts = new FakeTts();
        var conversation = new FakeConversation { ScheduledEndUtc = DateTime.UtcNow.AddSeconds(-1) };
        var transport = new FakeTeamsAudioTransport();
        var hungUp = 0;
        var pipeline = CreatePipeline(
            speech,
            conversation,
            tts,
            hangUp: () =>
            {
                Interlocked.Exchange(ref hungUp, 1);
                transport.Detach();
                return Task.CompletedTask;
            });
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var running = pipeline.RunAsync(transport, cts.Token);

        await WaitUntilAsync(() => speech.Started, cts.Token);
        await WaitUntilAsync(() => tts.LastText?.Contains("Would you like to continue") == true, cts.Token);
        speech.RaiseFinal("No, that's enough for today.");
        await running.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(1, hungUp);
        Assert.Equal(0, conversation.Calls);
        Assert.Equal("Thank you for your time today. Goodbye.", tts.LastText);
    }

    [Fact]
    public async Task CheckIn_NotArmedForInterviews()
    {
        var speech = new FakeSpeechSession();
        var tts = new FakeTts();
        var transport = new FakeTeamsAudioTransport();
        var conversation = new FakeConversation
        {
            IsInterview = true,
            ScheduledEndUtc = DateTime.UtcNow.AddSeconds(-1),
        };
        var pipeline = CreatePipeline(speech, conversation, tts);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var running = pipeline.RunAsync(transport, cts.Token);

        await WaitUntilAsync(() => speech.Started, cts.Token);
        await Task.Delay(1500, cts.Token);

        Assert.DoesNotContain("Would you like to continue", tts.LastText ?? string.Empty);

        cts.Cancel();
        await running;
    }

    [Fact]
    public async Task QuietSocket_SendsSilenceUntilSpeechIsReady()
    {
        var speech = new FakeSpeechSession();
        var conversation = new FakeConversation();
        var transport = new FakeTeamsAudioTransport();
        var pipeline = CreatePipeline(speech, conversation, new FakeTts());
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var running = pipeline.RunAsync(transport, cts.Token);

        await WaitUntilAsync(() => transport.SentCount >= 3, cts.Token);
        var quietFrames = transport.Snapshot();

        Assert.All(quietFrames, frame =>
        {
            Assert.Equal(PcmFrameAssembler.Pcm16KMono20MsBytes, frame.Length);
            Assert.All(frame, b => Assert.Equal(0, b));
        });
        Assert.Equal(0, conversation.Calls);

        cts.Cancel();
        await running;
    }

    [Fact]
    public async Task OpeningLine_IsHeardWhileListeningAlreadyStarted()
    {
        var speech = new FakeSpeechSession();
        var tts = new FakeTts
        {
            StreamDelay = TimeSpan.FromMilliseconds(800),
            Audio = LoudPcmFrame()
        };
        var transport = new FakeTeamsAudioTransport();
        var pipeline = CreatePipeline(speech, new FakeConversation(), tts);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var running = pipeline.RunAsync(
            transport,
            cts.Token,
            _ => Task.FromResult<string?>("Hi, I'm John."));

        await WaitUntilAsync(() => speech.Started && transport.SentCount >= 2, cts.Token);
        Assert.Equal(0, tts.Chunks);

        await WaitUntilAsync(() => tts.Chunks >= 1 && transport.Snapshot().Any(frame => frame.Any(b => b != 0)), cts.Token);
        Assert.Equal("Hi, I'm John.", tts.LastText);

        cts.Cancel();
        await running;
    }

    [Fact]
    public async Task LearnerTalkingOverCoach_StopsPlayback()
    {
        var speech = new FakeSpeechSession();
        var tts = new FakeTts { StreamDelay = TimeSpan.FromSeconds(2) };
        var transport = new FakeTeamsAudioTransport();
        var pipeline = CreatePipeline(speech, new FakeConversation(), tts);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var running = pipeline.RunAsync(transport, cts.Token);

        await WaitUntilAsync(() => speech.Started, cts.Token);
        speech.RaiseFinal("Can we start the kickoff now?");
        await WaitUntilAsync(() => transport.IsPlaying, cts.Token);
        await Task.Delay(300, cts.Token);

        for (var i = 0; i < 24; i++)
        {
            transport.RaisePcm(LoudPcmFrame());
            await Task.Delay(20, cts.Token);
        }

        await WaitUntilAsync(() => !transport.IsPlaying, cts.Token);

        cts.Cancel();
        await running;
    }

    [Fact]
    public async Task BriefOverlap_DoesNotStopPlayback()
    {
        var speech = new FakeSpeechSession();
        var tts = new FakeTts { StreamDelay = TimeSpan.FromSeconds(2) };
        var transport = new FakeTeamsAudioTransport();
        var pipeline = CreatePipeline(speech, new FakeConversation(), tts);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var running = pipeline.RunAsync(transport, cts.Token);

        await WaitUntilAsync(() => speech.Started, cts.Token);
        speech.RaiseFinal("Can we start the kickoff now?");
        await WaitUntilAsync(() => transport.IsPlaying, cts.Token);
        await Task.Delay(300, cts.Token);

        for (var i = 0; i < 10; i++)
        {
            transport.RaisePcm(LoudPcmFrame());
            await Task.Delay(20, cts.Token);
        }

        Assert.True(transport.IsPlaying);

        cts.Cancel();
        await running;
    }

    private static byte[] LoudPcmFrame()
    {
        var pcm = new byte[PcmFrameAssembler.Pcm16KMono20MsBytes];
        for (var i = 0; i < pcm.Length; i += 2)
        {
            BitConverter.GetBytes((short)18000).CopyTo(pcm, i);
        }

        return pcm;
    }

    private static LiveAudioPipeline CreatePipeline(
        FakeSpeechSession speech,
        ILiveConversation conversation,
        ITextToSpeechService tts,
        Func<Task>? hangUp = null)
        => new(
            new StubSpeechFactory(speech),
            tts,
            conversation,
            Options.Create(new TeamsMediaOptions
            {
                FrameDurationMilliseconds = 20,
                RequestTimeoutSeconds = 30,
                BargeInVoiceRmsThreshold = 1800,
                BargeInInitialGraceMilliseconds = 300,
                BargeInSustainedSpeechMilliseconds = 450,
                BargeInMaximumSilentGapMilliseconds = 80
            }),
            NullLogger<LiveAudioPipeline>.Instance,
            hangUp);

    private static async Task WaitUntilAsync(Func<bool> condition, CancellationToken cancellationToken)
    {
        while (!condition())
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Delay(20, cancellationToken);
        }
    }

    private sealed class StubSpeechFactory(FakeSpeechSession session) : ISpeechSessionFactory
    {
        public ISpeechSession Create(uint sampleRate = 16000, int? segmentationSilenceTimeoutMs = null) => session;
    }

    private sealed class FakeSpeechSession : ISpeechSession
    {
        public List<byte[]> Written { get; } = [];
        public bool Started { get; private set; }
        public bool Stopped { get; private set; }
        public bool Disposed { get; private set; }

        public event Action<string>? SpeechRecognized;
#pragma warning disable CS0067
        public event Action<string>? SpeechRecognizing;
        public event Action<string>? RecognitionError;
#pragma warning restore CS0067

        public Task StartAsync()
        {
            Started = true;
            return Task.CompletedTask;
        }

        public void WritePcm(byte[] pcm)
        {
            if (pcm is { Length: > 0 })
            {
                Written.Add(pcm);
            }
        }

        public Task StopAsync()
        {
            Stopped = true;
            return Task.CompletedTask;
        }

        public void CloseInput()
        {
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }

        public void RaiseFinal(string text) => SpeechRecognized?.Invoke(text);
    }

    private sealed class FakeConversation : ILiveConversation
    {
        private int _calls;
        private int _concurrent;

        public Guid SessionId { get; } = Guid.NewGuid();
        public string CustomerVoiceName => "en-US-JennyNeural";
        public int Calls => Volatile.Read(ref _calls);
        public int MaxConcurrent { get; private set; }
        public TimeSpan Delay { get; set; }
        public string? LastTranscript { get; private set; }
        public string Reply { get; set; } = "Hello from the customer.";
        public bool IsInterview { get; set; }
        public bool ReplyEndsInterview { get; set; }
        public DateTime? ScheduledEndUtc { get; set; }

        public async Task<ConversationTurnResult?> ReplyToTranscriptAsync(
            string transcript,
            CancellationToken cancellationToken = default)
        {
            LastTranscript = transcript;
            Interlocked.Increment(ref _calls);
            var current = Interlocked.Increment(ref _concurrent);
            MaxConcurrent = Math.Max(MaxConcurrent, current);
            try
            {
                if (Delay > TimeSpan.Zero)
                {
                    await Task.Delay(Delay, cancellationToken);
                }

                return new ConversationTurnResult
                {
                    SessionId = SessionId,
                    UserText = transcript,
                    AiText = Reply,
                    EndsInterview = ReplyEndsInterview,
                };
            }
            finally
            {
                Interlocked.Decrement(ref _concurrent);
            }
        }
    }

    // Keep Calls as a simple property used by tests; sync with _calls.
    private sealed class FakeTts : ITextToSpeechService
    {
        public int Calls { get; private set; }
        public int Chunks { get; private set; }
        public string? LastText { get; private set; }
        public byte[] Audio { get; set; } = new byte[PcmFrameAssembler.Pcm16KMono20MsBytes];
        public TimeSpan StreamDelay { get; set; }

        public Task<byte[]?> SynthesizePcmAsync(
            string text,
            CancellationToken cancellationToken = default,
            string? voiceName = null)
        {
            Calls++;
            LastText = text;
            return Task.FromResult<byte[]?>(Audio);
        }

        public async Task SynthesizeStreamingAsync(
            string text,
            Action<byte[]> onPcmChunk,
            CancellationToken cancellationToken = default,
            string? voiceName = null)
        {
            Calls++;
            LastText = text;
            if (StreamDelay > TimeSpan.Zero)
            {
                await Task.Delay(StreamDelay, cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            onPcmChunk(Audio);
            Chunks++;
        }

        public string WriteWavFile(byte[] pcm, int sampleRate = 16000, string fileName = "phase6.wav")
            => fileName;
    }

    private sealed class FakeTeamsAudioTransport : ITeamsAudioTransport
    {
        private readonly object _sentGate = new();
        private readonly List<byte[]> _sent = [];

        public bool IsConnected { get; private set; } = true;
        public bool IsPlaying { get; set; }
        public List<byte[]> Sent
        {
            get
            {
                lock (_sentGate)
                {
                    return _sent.ToList();
                }
            }
        }

        public int SentCount
        {
            get
            {
                lock (_sentGate)
                {
                    return _sent.Count;
                }
            }
        }

        public event Action<byte[]>? PcmReceived;
        public event Action? Disconnected;

        public Task WaitUntilSendReadyAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public bool TrySendFrame(byte[] pcmFrame, long timestamp)
        {
            lock (_sentGate)
            {
                _sent.Add(pcmFrame);
            }

            return true;
        }

        public byte[][] Snapshot()
        {
            lock (_sentGate)
            {
                return _sent.ToArray();
            }
        }

        public void Detach()
        {
            IsConnected = false;
            Disconnected?.Invoke();
        }

        public void RaisePcm(byte[] pcm) => PcmReceived?.Invoke(pcm);
    }
}
