using System.Runtime.InteropServices;
using Microsoft.Skype.Bots.Media;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

public sealed class TeamsMediaService
{
    private readonly ILogger<TeamsMediaService> _logger;
    private IAudioSocket? _audioSocket;
    private Action<byte[]>? _incomingPcm;
    private int _isPlaying;

    public TeamsMediaService(ILogger<TeamsMediaService> logger)
    {
        _logger = logger;
    }

    public bool HasLiveSocket => _audioSocket is not null;

    public bool IsPlaying
    {
        get => Volatile.Read(ref _isPlaying) == 1;
        set => Volatile.Write(ref _isPlaying, value ? 1 : 0);
    }

    public void Attach(IAudioSocket? socket)
    {
        if (_audioSocket is not null)
        {
            _audioSocket.AudioMediaReceived -= OnAudioMediaReceived;
        }

        _audioSocket = socket;
        if (_audioSocket is not null)
        {
            _audioSocket.AudioMediaReceived += OnAudioMediaReceived;
            _logger.LogInformation("Phase 7: Teams audio socket attached (Pcm16K send/recv).");
        }
        else
        {
            _logger.LogInformation("Phase 7: no Teams audio socket attached.");
        }
    }

    public void SetIncomingHandler(Action<byte[]>? handler) => _incomingPcm = handler;

    public async Task SendPcmAsync(byte[] pcm, int frameDurationMs, CancellationToken cancellationToken = default)
    {
        if (_audioSocket is null)
        {
            _logger.LogWarning(
                "Phase 7 skipped sending TTS to Teams. Set TeamsMedia:EnableLiveTeamsMedia=true and complete cert/FQDN/media ports on a Windows x64 host. Existing Call learner / Add AI were not changed.");
            return;
        }

        IsPlaying = true;
        try
        {
            var frameBytes = 16000 * 2 * Math.Max(10, frameDurationMs) / 1000;
            long timestamp = 0;
            var offset = 0;
            var sent = 0;
            while (offset < pcm.Length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var length = Math.Min(frameBytes, pcm.Length - offset);
                var slice = new byte[frameBytes];
                Buffer.BlockCopy(pcm, offset, slice, 0, length);
                using var buffer = new PcmAudioSendBuffer(slice, timestamp);
                _audioSocket.Send(buffer);
                timestamp += frameDurationMs * 10_000L;
                offset += length;
                sent++;
                await Task.Delay(frameDurationMs, cancellationToken).ConfigureAwait(false);
            }

            _logger.LogInformation("Phase 7 sent {Frames} PCM frames into the Teams audio socket.", sent);
        }
        finally
        {
            IsPlaying = false;
        }
    }

    private void OnAudioMediaReceived(object? sender, AudioMediaReceivedEventArgs e)
    {
        try
        {
            if (IsPlaying || _incomingPcm is null || e.Buffer.Length <= 0)
            {
                return;
            }

            var length = (int)e.Buffer.Length;
            var pcm = new byte[length];
            Marshal.Copy(e.Buffer.Data, pcm, 0, length);
            _incomingPcm(pcm);
        }
        finally
        {
            e.Buffer.Dispose();
        }
    }
}
