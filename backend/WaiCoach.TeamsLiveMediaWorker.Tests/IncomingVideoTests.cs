using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Skype.Bots.Media;
using WaiCoach.TeamsLiveMediaWorker.Models;
using WaiCoach.TeamsLiveMediaWorker.Services;

namespace WaiCoach.TeamsLiveMediaWorker.Tests;

public sealed class IncomingVideoPipelineTests
{
    [Fact]
    public void VideoSocketSettings_AreReceiveOnlyNv12()
    {
        var settings = IncomingVideoSocketSettings.CreateReceiveOnly();
        Assert.Equal(StreamDirection.Recvonly, settings.StreamDirections);
        Assert.Equal(VideoColorFormat.NV12, settings.ReceiveColorFormat);
        Assert.Equal(MediaType.Video, settings.MediaType);
        Assert.True(settings.SupportedSendVideoFormats is null || settings.SupportedSendVideoFormats.Count == 0);
    }

    [Fact]
    public async Task FrameMetadata_IsProcessedByBackgroundPump()
    {
        var pipeline = new IncomingVideoPipeline(NullLogger.Instance, queueCapacity: 8);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var running = pipeline.RunAsync(cts.Token);

        var frame = new IncomingVideoFrame(1280, 720, "NV12", 30, 12345, 42, 0, "participant-1");
        Assert.True(pipeline.TryEnqueue(frame));
        await WaitUntilAsync(() => pipeline.ProcessedCount >= 1, cts.Token);

        Assert.Equal(1, pipeline.ReceivedCount);
        Assert.Equal(0, pipeline.DroppedCount);
        Assert.Equal(1280, frame.Width);
        Assert.Equal(720, frame.Height);
        Assert.Equal("NV12", frame.ColorFormat);
        Assert.Equal(30, frame.FrameRate);
        Assert.Equal(12345, frame.Timestamp);
        Assert.Equal(42u, frame.MediaSourceId);
        Assert.Equal("participant-1", frame.ParticipantId);

        pipeline.Complete();
        await running;
    }

    [Fact]
    public void QueueOverflow_DropsFramesSafely()
    {
        var pipeline = new IncomingVideoPipeline(NullLogger.Instance, queueCapacity: 2);
        var accepted = 0;
        for (var i = 0; i < 8; i++)
        {
            if (pipeline.TryEnqueue(new IncomingVideoFrame(640, 360, "NV12", 15, i, 1, 0, "p")))
            {
                accepted++;
            }
        }

        Assert.Equal(2, accepted);
        Assert.Equal(8, pipeline.ReceivedCount);
        Assert.Equal(6, pipeline.DroppedCount);
        Assert.Equal(0, pipeline.ProcessedCount);
    }

    [Fact]
    public async Task VideoDisconnect_CompletesPump()
    {
        var pipeline = new IncomingVideoPipeline(NullLogger.Instance, queueCapacity: 4);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var running = pipeline.RunAsync(cts.Token);
        pipeline.TryEnqueue(new IncomingVideoFrame(320, 180, "NV12", 7.5, 1, 9, 0, "p"));
        await WaitUntilAsync(() => pipeline.ProcessedCount >= 1, cts.Token);
        pipeline.Complete();
        await running.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(1, pipeline.ProcessedCount);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, CancellationToken cancellationToken)
    {
        while (!condition())
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Delay(10, cancellationToken);
        }
    }
}

public sealed class IncomingVideoSubscriptionCoordinatorTests
{
    [Fact]
    public void ParticipantWithCamera_IsSubscribed()
    {
        var coordinator = new IncomingVideoSubscriptionCoordinator();
        var change = coordinator.Evaluate(
            [new VideoParticipant("user-1", 77, IsBotOrApplication: false, IsInLobby: false)],
            receiveActive: true);

        Assert.Equal(VideoSubscriptionAction.Subscribe, change.Action);
        Assert.Equal("user-1", change.ParticipantId);
        Assert.Equal(77u, change.MediaSourceId);
        Assert.Equal("user-1", coordinator.SubscribedParticipantId);
    }

    [Fact]
    public void ParticipantWithoutCamera_IsNotSubscribed()
    {
        var coordinator = new IncomingVideoSubscriptionCoordinator();
        var change = coordinator.Evaluate(
            [new VideoParticipant("user-1", null, false, false)],
            receiveActive: true);

        Assert.Equal(VideoSubscriptionAction.None, change.Action);
        Assert.Null(coordinator.SubscribedParticipantId);
    }

    [Fact]
    public void BotAndLobbyParticipants_AreIgnored()
    {
        var coordinator = new IncomingVideoSubscriptionCoordinator();
        var change = coordinator.Evaluate(
            [
                new VideoParticipant("bot", 11, IsBotOrApplication: true, IsInLobby: false),
                new VideoParticipant("lobby", 12, IsBotOrApplication: false, IsInLobby: true)
            ],
            receiveActive: true);

        Assert.Equal(VideoSubscriptionAction.None, change.Action);
    }

    [Fact]
    public void ParticipantLeaving_Unsubscribes()
    {
        var coordinator = new IncomingVideoSubscriptionCoordinator();
        coordinator.Evaluate(
            [new VideoParticipant("user-1", 77, false, false)],
            receiveActive: true);

        var change = coordinator.Evaluate([], receiveActive: true);

        Assert.Equal(VideoSubscriptionAction.Unsubscribe, change.Action);
        Assert.Equal("user-1", change.ParticipantId);
        Assert.Null(coordinator.SubscribedParticipantId);
    }

    [Fact]
    public void CameraOff_UnsubscribesCurrentParticipant()
    {
        var coordinator = new IncomingVideoSubscriptionCoordinator();
        coordinator.Evaluate(
            [new VideoParticipant("user-1", 77, false, false)],
            receiveActive: true);

        var change = coordinator.Evaluate(
            [new VideoParticipant("user-1", null, false, false)],
            receiveActive: true);

        Assert.Equal(VideoSubscriptionAction.Unsubscribe, change.Action);
        Assert.Null(coordinator.SubscribedParticipantId);
    }

    [Fact]
    public void ReceiveInactive_Unsubscribes()
    {
        var coordinator = new IncomingVideoSubscriptionCoordinator();
        coordinator.Evaluate(
            [new VideoParticipant("user-1", 77, false, false)],
            receiveActive: true);

        var change = coordinator.Evaluate(
            [new VideoParticipant("user-1", 77, false, false)],
            receiveActive: false);

        Assert.Equal(VideoSubscriptionAction.Unsubscribe, change.Action);
    }

    [Fact]
    public void ReplacementParticipant_ReplacesSubscription()
    {
        var coordinator = new IncomingVideoSubscriptionCoordinator();
        coordinator.Evaluate(
            [new VideoParticipant("user-1", 77, false, false)],
            receiveActive: true);

        var change = coordinator.Evaluate(
            [new VideoParticipant("user-2", 88, false, false)],
            receiveActive: true);

        Assert.Equal(VideoSubscriptionAction.Replace, change.Action);
        Assert.Equal("user-2", change.ParticipantId);
        Assert.Equal(88u, change.MediaSourceId);
    }
}

public sealed class IncomingVideoRosterMappingTests
{
    [Fact]
    public void MapsSendReceiveVideoSourceId()
    {
        var participant = new Microsoft.Graph.Models.Participant
        {
            Id = "roster-1",
            Info = new Microsoft.Graph.Models.ParticipantInfo
            {
                Identity = new Microsoft.Graph.Models.IdentitySet
                {
                    User = new Microsoft.Graph.Models.Identity { Id = "user-guid" }
                }
            },
            MediaStreams =
            [
                new Microsoft.Graph.Models.MediaStream
                {
                    MediaType = Microsoft.Graph.Models.Modality.Audio,
                    SourceId = "9"
                },
                new Microsoft.Graph.Models.MediaStream
                {
                    MediaType = Microsoft.Graph.Models.Modality.Video,
                    Direction = Microsoft.Graph.Models.MediaDirection.SendReceive,
                    SourceId = "4242"
                }
            ]
        };

        var mapped = TeamsCallService.ToVideoParticipant("roster-1", participant, botAppId: "bot-app");
        Assert.Equal("roster-1", mapped.Id);
        Assert.Equal(4242u, mapped.VideoMediaSourceId);
        Assert.False(mapped.IsBotOrApplication);
    }

    [Fact]
    public void ParticipantWithoutVideoStream_HasNoSourceId()
    {
        var participant = new Microsoft.Graph.Models.Participant
        {
            Id = "roster-2",
            MediaStreams =
            [
                new Microsoft.Graph.Models.MediaStream
                {
                    MediaType = Microsoft.Graph.Models.Modality.Audio,
                    Direction = Microsoft.Graph.Models.MediaDirection.SendReceive,
                    SourceId = "3"
                }
            ]
        };

        Assert.Null(TeamsCallService.TryGetVideoMediaSourceId(participant));
        var mapped = TeamsCallService.ToVideoParticipant("roster-2", participant, null);
        Assert.Null(mapped.VideoMediaSourceId);
    }

    [Fact]
    public void ApplicationParticipant_IsMarkedAsBot()
    {
        var participant = new Microsoft.Graph.Models.Participant
        {
            Id = "bot-1",
            Info = new Microsoft.Graph.Models.ParticipantInfo
            {
                Identity = new Microsoft.Graph.Models.IdentitySet
                {
                    Application = new Microsoft.Graph.Models.Identity { Id = "bot-app" }
                }
            },
            MediaStreams =
            [
                new Microsoft.Graph.Models.MediaStream
                {
                    MediaType = Microsoft.Graph.Models.Modality.Video,
                    Direction = Microsoft.Graph.Models.MediaDirection.SendReceive,
                    SourceId = "1"
                }
            ]
        };

        var mapped = TeamsCallService.ToVideoParticipant("bot-1", participant, "bot-app");
        Assert.True(mapped.IsBotOrApplication);
    }
}

public sealed class IncomingVideoDoesNotBlockAudioTests
{
    [Fact]
    public async Task VideoQueueOverflow_DoesNotStopAudioTransport()
    {
        var speech = new RecordingSpeech();
        var transport = new LiveAudioPipelineTestsTransport();
        var video = new IncomingVideoPipeline(NullLogger.Instance, queueCapacity: 2);
        for (var i = 0; i < 20; i++)
        {
            video.TryEnqueue(new IncomingVideoFrame(640, 360, "NV12", 30, i, 1, 0, "p"));
        }

        Assert.True(video.DroppedCount > 0);

        var pipeline = new LiveAudioPipeline(
            new RecordingSpeechFactory(speech),
            new NoopTts(),
            new NoopConversation(),
            Microsoft.Extensions.Options.Options.Create(new WaiCoach.TeamsLiveMediaWorker.Configuration.TeamsMediaOptions
            {
                FrameDurationMilliseconds = 20
            }),
            NullLogger<LiveAudioPipeline>.Instance);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var running = pipeline.RunAsync(transport, cts.Token);
        await WaitUntilAsync(() => speech.Started, cts.Token);
        var frame = new byte[PcmFrameAssembler.Pcm16KMono20MsBytes];
        transport.RaisePcm(frame);
        await WaitUntilAsync(() => speech.Written.Count > 0, cts.Token);

        Assert.True(transport.IsConnected);
        Assert.Equal(frame.Length, speech.Written[0].Length);

        cts.Cancel();
        await running;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, CancellationToken cancellationToken)
    {
        while (!condition())
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Delay(10, cancellationToken);
        }
    }

    private sealed class RecordingSpeechFactory(RecordingSpeech session) : ISpeechSessionFactory
    {
        public ISpeechSession Create(uint sampleRate = 16000, int? segmentationSilenceTimeoutMs = null) => session;
    }

    private sealed class RecordingSpeech : ISpeechSession
    {
        public bool Started { get; private set; }
        public List<byte[]> Written { get; } = [];

        public event Action<string>? SpeechRecognized
        {
            add { }
            remove { }
        }

        public event Action<string>? SpeechRecognizing
        {
            add { }
            remove { }
        }

        public event Action<string>? RecognitionError
        {
            add { }
            remove { }
        }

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

        public Task StopAsync() => Task.CompletedTask;

        public void CloseInput()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class NoopConversation : ILiveConversation
    {
        public Guid SessionId { get; } = Guid.NewGuid();
        public string CustomerVoiceName => "en-US-JennyNeural";

        public Task<ConversationTurnResult?> ReplyToTranscriptAsync(
            string transcript,
            CancellationToken cancellationToken = default)
            => Task.FromResult<ConversationTurnResult?>(null);
    }

    private sealed class NoopTts : ITextToSpeechService
    {
        public Task<byte[]?> SynthesizePcmAsync(
            string text,
            CancellationToken cancellationToken = default,
            string? voiceName = null)
            => Task.FromResult<byte[]?>(null);

        public Task SynthesizeStreamingAsync(
            string text,
            Action<byte[]> onPcmChunk,
            CancellationToken cancellationToken = default,
            string? voiceName = null)
            => Task.CompletedTask;

        public string WriteWavFile(byte[] pcm, int sampleRate = 16000, string fileName = "phase6.wav")
            => fileName;
    }

    private sealed class LiveAudioPipelineTestsTransport : ITeamsAudioTransport
    {
        public bool IsConnected { get; private set; } = true;
        public bool IsPlaying { get; set; }

        public event Action<byte[]>? PcmReceived;
        public event Action? Disconnected;

        public Task WaitUntilSendReadyAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public bool TrySendFrame(byte[] pcmFrame, long timestamp) => true;

        public void Detach()
        {
            IsConnected = false;
            Disconnected?.Invoke();
        }

        public void RaisePcm(byte[] pcm) => PcmReceived?.Invoke(pcm);
    }
}
