using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Skype.Bots.Media;
using WaiCoach.TeamsLiveMediaWorker.Models;
using WaiCoach.TeamsLiveMediaWorker.Services;

namespace WaiCoach.TeamsLiveMediaWorker.Tests;

public sealed class OutgoingVideoSocketSettingsTests
{
    [Fact]
    public void SendSocket_IsH264SendOnlyWithRequired180pFormats()
    {
        var settings = OutgoingVideoSocketSettings.CreateH264Send();
        Assert.Equal(StreamDirection.Sendonly, settings.StreamDirections);
        Assert.Equal(MediaType.Video, settings.MediaType);
        Assert.Equal(1u, settings.MaxConcurrentSendStreams);
        Assert.NotNull(settings.SupportedSendVideoFormats);
        Assert.Contains(VideoFormat.H264_320x180_15Fps, settings.SupportedSendVideoFormats);
        Assert.Contains(VideoFormat.H264_320x180_7_5Fps, settings.SupportedSendVideoFormats);
        Assert.Contains(VideoFormat.H264_320x180_3_75Fps, settings.SupportedSendVideoFormats);
        Assert.Contains(VideoFormat.H264_320x180_1_875Fps, settings.SupportedSendVideoFormats);
        Assert.Contains(VideoFormat.H264_640x360_30Fps, settings.SupportedSendVideoFormats);
        Assert.Equal(VideoFormat.H264_640x360_30Fps, OutgoingVideoSocketSettings.PrimarySendFormat);
        Assert.Equal(640, OutgoingVideoSocketSettings.Width);
        Assert.Equal(360, OutgoingVideoSocketSettings.Height);
        Assert.Equal(30, OutgoingVideoSocketSettings.FramesPerSecond);
    }
}

public sealed class ColorBarTestPatternTests
{
    [Fact]
    public void NextNv12_IsDeterministicAndMoves()
    {
        var pattern = new ColorBarTestPattern();
        var first = pattern.NextNv12();
        var second = pattern.NextNv12();
        Assert.Equal(ColorBarTestPattern.Width * ColorBarTestPattern.Height * 3 / 2, first.Length);
        Assert.Equal(first.Length, second.Length);
        Assert.False(first.SequenceEqual(second));
        Assert.Equal(2, pattern.FrameIndex);

        var replay = new byte[first.Length];
        ColorBarTestPattern.RenderNv12(replay, 0);
        Assert.Equal(first, replay);
    }
}

public sealed class CoachPortraitPatternTests
{
    [Fact]
    public void Speaking_ChangesTheMouthPixels()
    {
        var silent = new byte[CoachPortraitPattern.Width * CoachPortraitPattern.Height * 3 / 2];
        var talking = new byte[silent.Length];
        CoachPortraitPattern.Render(silent, "female", mouthOpen: false, blink: false);
        CoachPortraitPattern.Render(talking, "female", mouthOpen: true, blink: false);

        Assert.False(silent.SequenceEqual(talking));
        Assert.Equal("feminine", CoachPortraitPattern.StyleName("female"));
        Assert.Equal("masculine", CoachPortraitPattern.StyleName("male"));
        Assert.Equal("neutral", CoachPortraitPattern.StyleName(null));
    }

    [Fact]
    public void Controller_UsesPortraitAndSpeakingSource()
    {
        var encoder = new FakeH264Encoder();
        var sink = new FakeOutgoingVideoSink { IsSendActive = true };
        var speaking = false;
        var controller = new OutgoingVideoController(encoder, NullLogger.Instance);
        controller.SetSpeakingSource(() => speaking);
        controller.SetPortraitStyle("female");

        controller.ProduceAndSend(sink, 0, 1);
        var silent = encoder.LastNv12!.ToArray();
        speaking = true;
        controller.ProduceAndSend(sink, 10_000, 1);

        Assert.Equal("feminine", controller.PortraitStyle);
        Assert.False(silent.SequenceEqual(encoder.LastNv12!));
    }

    [Fact]
    public void MouthFollowsAudioLevel_AndClosesInSilence()
    {
        var pattern = new CoachPortraitPattern();
        Assert.Null(pattern.PhotoPath);
        pattern.SetStyle("female");

        var closed = pattern.NextNv12FromLevel(0);
        Assert.Equal(0, pattern.MouthOpenness);

        pattern.NextNv12FromLevel(0.04);
        var open = pattern.NextNv12FromLevel(0.04);
        Assert.True(pattern.MouthOpenness > 0.85);
        Assert.False(closed.SequenceEqual(open));

        var previewDir = Environment.GetEnvironmentVariable("WAICOACH_PORTRAIT_PREVIEW");
        if (!string.IsNullOrWhiteSpace(previewDir))
        {
            byte[] shown = open;
            for (var i = 0; i < 6; i++)
            {
                shown = pattern.NextNv12FromLevel(0.04);
            }

            Directory.CreateDirectory(previewDir);
            Nv12Preview.Save(shown, Path.Combine(previewDir, "portrait-drawn.png"));
        }

        for (var i = 0; i < 8; i++)
        {
            pattern.NextNv12FromLevel(0.003);
        }

        Assert.Equal(0, pattern.MouthOpenness);
    }

    [Fact]
    public void PcmRms_MeasuresLoudness()
    {
        Assert.Equal(0, TeamsMediaService.PcmRms(new byte[640]));

        var pcm = new byte[640];
        for (var i = 0; i < 320; i++)
        {
            var sample = (short)(Math.Sin(i * 2 * Math.PI / 32) * short.MaxValue);
            pcm[i * 2] = (byte)sample;
            pcm[i * 2 + 1] = (byte)(sample >> 8);
        }

        Assert.InRange(TeamsMediaService.PcmRms(pcm), 0.69, 0.72);
    }

    [Fact]
    public void PhotoPortrait_OpensJawOnlyWhenSpeaking()
    {
        var photo = CoachPhotoPortrait.ForStyle("feminine");
        Assert.NotNull(photo);
        Assert.True(photo!.HasMouth);
        Assert.Same(photo, CoachPhotoPortrait.ForStyle("neutral"));

        var frameSize = CoachPhotoPortrait.Width * CoachPhotoPortrait.Height * 3 / 2;
        var silent = new byte[frameSize];
        var half = new byte[frameSize];
        var open = new byte[frameSize];
        photo.Render(silent, 0, 0);
        photo.Render(half, 0.5, 0);
        photo.Render(open, 1, 0);
        var blink = new byte[frameSize];
        photo.Render(blink, 0, 1);

        Assert.False(silent.SequenceEqual(open));
        Assert.False(half.SequenceEqual(open));
        Assert.False(silent.SequenceEqual(blink));
        Assert.Equal(1, CoachPortraitPattern.BlinkAmount(1));
        Assert.Equal(0, CoachPortraitPattern.BlinkAmount(20));

        var previewDir = Environment.GetEnvironmentVariable("WAICOACH_PORTRAIT_PREVIEW");
        if (!string.IsNullOrWhiteSpace(previewDir))
        {
            Directory.CreateDirectory(previewDir);
            Nv12Preview.Save(silent, Path.Combine(previewDir, "portrait-silent.png"));
            Nv12Preview.Save(half, Path.Combine(previewDir, "portrait-half.png"));
            Nv12Preview.Save(open, Path.Combine(previewDir, "portrait-open.png"));
            Nv12Preview.Save(blink, Path.Combine(previewDir, "portrait-blink.png"));
        }
    }
}

internal static class Nv12Preview
{
    public static void Save(byte[] nv12, string path)
    {
        const int w = CoachPhotoPortrait.Width, h = CoachPhotoPortrait.Height;
        using var bmp = new System.Drawing.Bitmap(w, h);
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var c = nv12[y * w + x] - 16;
                var uv = w * h + (y / 2) * w + (x & ~1);
                var d = nv12[uv] - 128;
                var e = nv12[uv + 1] - 128;
                int r = Math.Clamp((298 * c + 409 * e + 128) >> 8, 0, 255);
                int g = Math.Clamp((298 * c - 100 * d - 208 * e + 128) >> 8, 0, 255);
                int b = Math.Clamp((298 * c + 516 * d + 128) >> 8, 0, 255);
                bmp.SetPixel(x, y, System.Drawing.Color.FromArgb(r, g, b));
            }
        }

        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }
}

public sealed class OutgoingVideoControllerTests
{
    [Fact]
    public void InactiveSendStatus_DoesNotSendFrames()
    {
        var encoder = new FakeH264Encoder();
        var sink = new FakeOutgoingVideoSink { IsSendActive = false };
        var controller = new OutgoingVideoController(encoder, NullLogger.Instance);

        var sent = controller.ProduceAndSend(sink, 0, 5);

        Assert.Equal(0, sent);
        Assert.Empty(sink.Sent);
        Assert.Equal(5, controller.SkippedWhileInactive);
        Assert.Empty(encoder.ForceKeyFlags);
    }

    [Fact]
    public void ActiveSendStatus_SendsEncodedFrames()
    {
        var encoder = new FakeH264Encoder();
        var sink = new FakeOutgoingVideoSink { IsSendActive = true };
        var controller = new OutgoingVideoController(encoder, NullLogger.Instance);

        var sent = controller.ProduceAndSend(sink, 1_000, 3);

        Assert.Equal(3, sent);
        Assert.Equal(3, sink.Sent.Count);
        Assert.Equal(3, controller.SentCount);
        Assert.True(encoder.ForceKeyFlags[0]);
        Assert.All(sink.Sent, item => Assert.True(H264AnnexB.ContainsStartCode(item.Frame.AnnexB)));
    }

    [Fact]
    public void KeyframeRequest_ForcesIdrOnNextFrame()
    {
        var encoder = new FakeH264Encoder();
        var sink = new FakeOutgoingVideoSink { IsSendActive = true };
        var controller = new OutgoingVideoController(encoder, NullLogger.Instance);
        controller.ProduceAndSend(sink, 0, 2);
        encoder.ForceKeyFlags.Clear();

        controller.RequestKeyframe();
        controller.ProduceAndSend(sink, 10_000, 1);

        Assert.True(encoder.ForceKeyFlags[0]);
        Assert.True(sink.Sent[^1].Frame.IsKeyFrame);
        Assert.True(H264AnnexB.ContainsIdr(sink.Sent[^1].Frame.AnnexB));
    }

    [Fact]
    public void FrameTimestamps_AdvanceByFixedStep()
    {
        var encoder = new FakeH264Encoder();
        var sink = new FakeOutgoingVideoSink { IsSendActive = true };
        var controller = new OutgoingVideoController(encoder, NullLogger.Instance);
        const long start = 50_000;

        controller.ProduceAndSend(sink, start, 4);

        Assert.Equal(4, sink.Sent.Count);
        for (var i = 0; i < sink.Sent.Count; i++)
        {
            Assert.Equal(start + i * OutgoingVideoSocketSettings.TimestampStep100Ns, sink.Sent[i].Timestamp);
        }

        Assert.Equal(10_000_000 / 30, OutgoingVideoSocketSettings.TimestampStep100Ns);
    }

    [Fact]
    public void EncoderFailure_DoesNotSendAndIsCounted()
    {
        var encoder = new FakeH264Encoder { ThrowOnEncode = true };
        var sink = new FakeOutgoingVideoSink { IsSendActive = true };
        var controller = new OutgoingVideoController(encoder, NullLogger.Instance);

        var sent = controller.ProduceAndSend(sink, 0, 3);

        Assert.Equal(0, sent);
        Assert.Empty(sink.Sent);
        Assert.Equal(3, controller.EncodeFailures);
    }

    [Fact]
    public void DisconnectCleanup_StopsSendingAndDisposesEncoder()
    {
        var encoder = new FakeH264Encoder();
        var sink = new FakeOutgoingVideoSink { IsSendActive = true };
        using var session = new OutgoingVideoSession(encoder, NullLogger.Instance, sink);
        session.HandleSendStatus(MediaSendStatus.Active);
        Assert.True(session.IsSendActive);
        Assert.True(sink.Sent.Count > 0);

        session.Dispose();

        Assert.True(encoder.Disposed);
        Assert.False(session.IsSendActive);
        var before = sink.Sent.Count;
        session.HandleSendStatus(MediaSendStatus.Active);
        session.PumpFrames(4);
        Assert.Equal(before, sink.Sent.Count);
    }
}

public sealed class OutgoingVideoSessionStatusTests
{
    [Fact]
    public void InactiveThenActive_GatesFrameSend()
    {
        var encoder = new FakeH264Encoder();
        var sink = new FakeOutgoingVideoSink();
        using var session = new OutgoingVideoSession(encoder, NullLogger.Instance, sink);

        session.HandleSendStatus(MediaSendStatus.Inactive);
        session.PumpFrames(4);
        Assert.Empty(sink.Sent);
        Assert.False(session.IsSendActive);

        session.HandleSendStatus(MediaSendStatus.Active);
        Assert.True(session.IsSendActive);
        Assert.True(sink.Sent.Count > 0);
    }
}

public sealed class H264EncoderOutputTests
{
    [Fact]
    public void FakeEncoder_EmitsAnnexBWithStartCodes()
    {
        var encoder = new FakeH264Encoder();
        var nv12 = new byte[OutgoingVideoSocketSettings.Width * OutgoingVideoSocketSettings.Height * 3 / 2];
        var idr = encoder.EncodeNv12(nv12, forceKeyFrame: true);
        var predicted = encoder.EncodeNv12(nv12, forceKeyFrame: false);

        Assert.True(H264AnnexB.ContainsStartCode(idr.AnnexB));
        Assert.True(H264AnnexB.ContainsIdr(idr.AnnexB));
        Assert.True(H264AnnexB.ContainsStartCode(predicted.AnnexB));
        Assert.False(H264AnnexB.ContainsIdr(predicted.AnnexB));
    }

    [Fact]
    public void LengthPrefixedAvc_IsConvertedToAnnexB()
    {
        var nalu = new byte[] { 0x65, 0x88, 0x99 };
        var avcc = new byte[] { 0, 0, 0, 3, 0x65, 0x88, 0x99 };
        var annexB = H264AnnexB.ToAnnexB(avcc);
        Assert.Equal(new byte[] { 0, 0, 0, 1, 0x65, 0x88, 0x99 }, annexB);
        Assert.True(H264AnnexB.ContainsIdr(annexB));
        Assert.Equal(nalu.Length + 4, annexB.Length);
    }

    [Fact]
    public void OpenH264Encoder_EmitsAnnexBIdr()
    {
        var created = OpenH264Encoder.TryCreate(NullLogger.Instance, out var encoder);
        using (encoder)
        {
            Assert.True(created);
            Assert.True(encoder.IsAvailable);
            var nv12 = new byte[OutgoingVideoSocketSettings.Width * OutgoingVideoSocketSettings.Height * 3 / 2];
            var frame = encoder.EncodeNv12(nv12, forceKeyFrame: true);
            Assert.True(frame.AnnexB.Length > 0);
            Assert.True(H264AnnexB.ContainsStartCode(frame.AnnexB));
            Assert.True(H264AnnexB.ContainsIdr(frame.AnnexB));
            Assert.Equal(OutgoingVideoSocketSettings.Width, frame.Width);
            Assert.Equal(OutgoingVideoSocketSettings.Height, frame.Height);
        }
    }

    [Fact]
    public void MediaFoundationEncoder_WhenAvailable_EmitsH264StartCodes()
    {
        var created = WindowsMediaFoundationH264Encoder.TryCreate(NullLogger.Instance, out var encoder);
        using (encoder)
        {
            if (!created || !encoder.IsAvailable)
            {
                Assert.False(encoder.IsAvailable);
                return;
            }

            var nv12 = new ColorBarTestPattern().NextNv12();
            var frame = encoder.EncodeNv12(nv12, forceKeyFrame: true);
            Assert.True(frame.AnnexB.Length > 0);
            Assert.True(H264AnnexB.ContainsStartCode(frame.AnnexB));
            Assert.Equal(OutgoingVideoSocketSettings.Width, frame.Width);
            Assert.Equal(OutgoingVideoSocketSettings.Height, frame.Height);
        }
    }
}

public sealed class OutgoingVideoDoesNotStopAudioTests
{
    [Fact]
    public async Task EncoderFailure_DoesNotStopAudioTransport()
    {
        var encoder = new FakeH264Encoder { ThrowOnEncode = true };
        var sink = new FakeOutgoingVideoSink { IsSendActive = true };
        var controller = new OutgoingVideoController(encoder, NullLogger.Instance);
        controller.ProduceAndSend(sink, 0, 8);
        Assert.True(controller.EncodeFailures > 0);
        Assert.Empty(sink.Sent);

        var speech = new RecordingSpeech();
        var transport = new LiveAudioPipelineTestsTransport();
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
        public ISpeechSession Create(uint sampleRate = 16000) => session;
    }

    private sealed class RecordingSpeech : ISpeechSession
    {
        public bool Started { get; private set; }
        public List<byte[]> Written { get; } = [];

        public event Action<string>? SpeechRecognized { add { } remove { } }
        public event Action<string>? SpeechRecognizing { add { } remove { } }
        public event Action<string>? RecognitionError { add { } remove { } }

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
        public string? CustomerVoiceName => null;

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

internal sealed class FakeOutgoingVideoSink : IOutgoingVideoSink
{
    public bool IsSendActive { get; set; } = true;

    public List<(EncodedVideoFrame Frame, long Timestamp)> Sent { get; } = [];

    public bool TrySend(EncodedVideoFrame frame, long timestamp)
    {
        Sent.Add((frame, timestamp));
        return true;
    }
}

internal sealed class FakeH264Encoder : IH264Encoder
{
    public bool IsAvailable { get; set; } = true;
    public bool ThrowOnEncode { get; set; }
    public bool Disposed { get; private set; }
    public int Width => OutgoingVideoSocketSettings.Width;
    public int Height => OutgoingVideoSocketSettings.Height;
    public int FramesPerSecond => OutgoingVideoSocketSettings.FramesPerSecond;
    public List<bool> ForceKeyFlags { get; } = [];
    public byte[]? LastNv12 { get; private set; }

    public EncodedVideoFrame EncodeNv12(ReadOnlySpan<byte> nv12, bool forceKeyFrame)
    {
        if (ThrowOnEncode)
        {
            throw new EncoderUnavailableException("encoder failed");
        }

        LastNv12 = nv12.ToArray();
        ForceKeyFlags.Add(forceKeyFrame);
        var nalType = forceKeyFrame ? (byte)0x65 : (byte)0x41;
        return new EncodedVideoFrame([0, 0, 0, 1, nalType, 0x00], forceKeyFrame, Width, Height);
    }

    public void Dispose() => Disposed = true;
}
