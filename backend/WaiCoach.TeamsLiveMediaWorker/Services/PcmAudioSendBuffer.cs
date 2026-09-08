using System.Runtime.InteropServices;
using Microsoft.Skype.Bots.Media;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

internal sealed class PcmAudioSendBuffer : AudioMediaBuffer
{
    public PcmAudioSendBuffer(byte[] pcm, long timestamp)
    {
        var handle = Marshal.AllocHGlobal(pcm.Length);
        Marshal.Copy(pcm, 0, handle, pcm.Length);
        Data = handle;
        Length = pcm.Length;
        AudioFormat = AudioFormat.Pcm16K;
        Timestamp = timestamp;
        IsSilence = pcm.All(b => b == 0);
    }

    protected override void Dispose(bool disposing)
    {
        if (Data != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(Data);
            Data = IntPtr.Zero;
        }
    }
}
