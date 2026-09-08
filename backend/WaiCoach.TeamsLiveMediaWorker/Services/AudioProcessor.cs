using Microsoft.Extensions.Options;
using WaiCoach.TeamsLiveMediaWorker.Configuration;
using WaiCoach.TeamsLiveMediaWorker.Models;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

/// <summary>
/// Phase 3: splits PCM into frames. Does not talk to Teams or Azure Speech.
/// </summary>
public sealed class AudioProcessor
{
    private readonly TeamsMediaOptions _options;
    private readonly IHostEnvironment _environment;
    private readonly ILogger<AudioProcessor> _logger;

    public AudioProcessor(
        IOptions<TeamsMediaOptions> options,
        IHostEnvironment environment,
        ILogger<AudioProcessor> logger)
    {
        _options = options.Value;
        _environment = environment;
        _logger = logger;
    }

    public IReadOnlyList<AudioFrame> ReadTestFrames()
    {
        var sampleRate = _options.SampleRate <= 0 ? 16000 : _options.SampleRate;
        var frameMs = Math.Clamp(_options.FrameDurationMilliseconds, 10, 100);
        var wavPath = ResolveWavPath();

        byte[] pcm;
        int bits = 16;
        int channels = 1;
        string source;

        if (!string.IsNullOrWhiteSpace(wavPath) && File.Exists(wavPath))
        {
            (pcm, sampleRate, bits, channels) = ReadWavPcm(File.ReadAllBytes(wavPath));
            source = wavPath;
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(_options.TestWavPath))
            {
                _logger.LogWarning("TestWavPath was set but the file was not found: {Path}. Using a generated tone.", wavPath);
            }

            pcm = GenerateSinePcm(sampleRate, durationSeconds: 1, frequencyHz: 440);
            source = "generated 440 Hz tone (1 s)";
        }

        var frames = SliceFrames(pcm, sampleRate, bits, channels, frameMs);
        _logger.LogInformation(
            "Phase 3 audio input: source={Source}, pcmBytes={PcmBytes}, sampleRate={SampleRate}, bits={Bits}, channels={Channels}, frames={Frames}, frameMs={FrameMs}",
            source,
            pcm.Length,
            sampleRate,
            bits,
            channels,
            frames.Count,
            frameMs);

        return frames;
    }

    public bool HasTestWavFile
    {
        get
        {
            var path = ResolveWavPath();
            return !string.IsNullOrWhiteSpace(path) && File.Exists(path);
        }
    }

    public IReadOnlyList<AudioFrame> ToFrames(byte[] pcm, int sampleRate, int bitsPerSample = 16, int channels = 1)
    {
        var frameMs = Math.Clamp(_options.FrameDurationMilliseconds, 10, 100);
        var frames = SliceFrames(pcm, sampleRate, bitsPerSample, channels, frameMs);
        _logger.LogInformation(
            "Sliced PCM into {Frames} frames ({PcmBytes} bytes, {SampleRate} Hz, {FrameMs} ms).",
            frames.Count,
            pcm.Length,
            sampleRate,
            frameMs);
        return frames;
    }

    private string ResolveWavPath()
    {
        var path = _options.TestWavPath?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        return Path.IsPathRooted(path)
            ? path
            : Path.GetFullPath(Path.Combine(_environment.ContentRootPath, path));
    }

    private static List<AudioFrame> SliceFrames(
        byte[] pcm,
        int sampleRate,
        int bitsPerSample,
        int channels,
        int frameMs)
    {
        var bytesPerSample = Math.Max(1, bitsPerSample / 8) * Math.Max(1, channels);
        var frameBytes = sampleRate * bytesPerSample * frameMs / 1000;
        if (frameBytes <= 0)
        {
            frameBytes = bytesPerSample;
        }

        var frames = new List<AudioFrame>();
        var offset = 0;
        var sequence = 0;
        while (offset < pcm.Length)
        {
            var length = Math.Min(frameBytes, pcm.Length - offset);
            var slice = new byte[length];
            Buffer.BlockCopy(pcm, offset, slice, 0, length);
            var durationMs = sampleRate == 0 ? frameMs : length * 1000.0 / (sampleRate * bytesPerSample);

            frames.Add(new AudioFrame
            {
                Pcm = slice,
                SampleRate = sampleRate,
                BitsPerSample = bitsPerSample,
                Channels = channels,
                Duration = TimeSpan.FromMilliseconds(durationMs),
                Sequence = sequence
            });

            offset += length;
            sequence++;
        }

        return frames;
    }

    private static byte[] GenerateSinePcm(int sampleRate, int durationSeconds, double frequencyHz)
    {
        var sampleCount = sampleRate * durationSeconds;
        var pcm = new byte[sampleCount * 2];
        for (var i = 0; i < sampleCount; i++)
        {
            var sample = (short)(Math.Sin(2 * Math.PI * frequencyHz * i / sampleRate) * 8000);
            pcm[i * 2] = (byte)(sample & 0xFF);
            pcm[i * 2 + 1] = (byte)((sample >> 8) & 0xFF);
        }

        return pcm;
    }

    private static (byte[] Pcm, int SampleRate, int BitsPerSample, int Channels) ReadWavPcm(byte[] audio)
    {
        const int defaultSampleRate = 16000;
        if (audio.Length < 44 || audio[0] != (byte)'R' || audio[8] != (byte)'W')
        {
            return (audio, defaultSampleRate, 16, 1);
        }

        var sampleRate = defaultSampleRate;
        var bits = 16;
        var channels = 1;
        var offset = 12;
        while (offset + 8 <= audio.Length)
        {
            var chunkId = System.Text.Encoding.ASCII.GetString(audio, offset, 4);
            var chunkSize = BitConverter.ToUInt32(audio, offset + 4);
            var dataStart = offset + 8;

            if (chunkId == "fmt " && dataStart + 16 <= audio.Length)
            {
                channels = BitConverter.ToUInt16(audio, dataStart + 2);
                sampleRate = (int)BitConverter.ToUInt32(audio, dataStart + 4);
                bits = BitConverter.ToUInt16(audio, dataStart + 14);
            }
            else if (chunkId == "data")
            {
                var available = Math.Max(0, audio.Length - dataStart);
                var length = (int)Math.Min(chunkSize == 0 ? (uint)available : chunkSize, (uint)available);
                var pcm = new byte[length];
                Buffer.BlockCopy(audio, dataStart, pcm, 0, length);
                return (pcm, sampleRate == 0 ? defaultSampleRate : sampleRate, bits == 0 ? 16 : bits, channels == 0 ? 1 : channels);
            }

            offset = dataStart + (int)chunkSize + (chunkSize % 2 == 0 ? 0 : 1);
        }

        return (audio, sampleRate, bits, channels);
    }
}
