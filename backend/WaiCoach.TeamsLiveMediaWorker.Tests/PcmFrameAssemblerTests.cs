using WaiCoach.TeamsLiveMediaWorker.Services;

namespace WaiCoach.TeamsLiveMediaWorker.Tests;

public sealed class PcmFrameAssemblerTests
{
    [Fact]
    public void Push_YieldsComplete20MsFrames()
    {
        var assembler = new PcmFrameAssembler();
        var chunk = new byte[assembler.FrameBytes * 2 + 20];
        for (var i = 0; i < chunk.Length; i++)
        {
            chunk[i] = (byte)(i % 256);
        }

        var frames = assembler.Push(chunk).ToList();
        Assert.Equal(2, frames.Count);
        Assert.Equal(assembler.FrameBytes, frames[0].Length);
        Assert.Equal(20, assembler.BufferedBytes);
        Assert.Equal(chunk[0], frames[0][0]);
    }

    [Fact]
    public void Flush_PadsLastFrameWithSilence()
    {
        var assembler = new PcmFrameAssembler(8);
        var frames = assembler.Push([1, 2, 3]).ToList();
        Assert.Empty(frames);

        var flushed = assembler.Flush(padWithSilence: true);
        Assert.NotNull(flushed);
        Assert.Equal(8, flushed!.Length);
        Assert.Equal(1, flushed[0]);
        Assert.Equal(2, flushed[1]);
        Assert.Equal(3, flushed[2]);
        Assert.Equal(0, flushed[7]);
    }

    [Fact]
    public void Push_IgnoresEmptyAndNullChunks()
    {
        var assembler = new PcmFrameAssembler();
        Assert.Empty(assembler.Push(null));
        Assert.Empty(assembler.Push([]));
        Assert.Equal(0, assembler.BufferedBytes);
    }
}
