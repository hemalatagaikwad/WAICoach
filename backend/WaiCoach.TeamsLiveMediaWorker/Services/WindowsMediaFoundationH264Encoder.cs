using System.Runtime.InteropServices;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

/// <summary>
/// Windows Media Foundation H.264 encoder.
/// Created via MFTEnumEx + IMFActivate when the encoder is registered as an MFT.
/// Falls back to CoCreate of known CLSIDs (Microsoft CMSH264EncoderMFT, Intel Quick Sync).
/// Chosen because it is already on Windows x64 — no OpenH264/FFmpeg/NVENC binary in the repo.
/// GOP = 30 frames (1s at 30fps); B-frames off (Skype media does not accept B-frames);
/// IDR on the first frame, every GOP, and on VideoKeyFrameNeeded.
/// </summary>
public sealed class WindowsMediaFoundationH264Encoder : IH264Encoder
{
    public const int DefaultBitrate = OutgoingVideoSocketSettings.BitrateBitsPerSecond;

    private static readonly object StartupGate = new();
    private static bool _mfStarted;

    private readonly ILogger _logger;
    private readonly object _gate = new();
    private IMFTransform? _transform;
    private ICodecAPI? _codecApi;
    private long _sampleTime;

    public WindowsMediaFoundationH264Encoder(ILogger logger, int width = OutgoingVideoSocketSettings.Width, int height = OutgoingVideoSocketSettings.Height)
    {
        _logger = logger;
        Width = width;
        Height = height;
        FramesPerSecond = OutgoingVideoSocketSettings.FramesPerSecond;
        Initialize();
    }

    public bool IsAvailable => _transform is not null;

    public int Width { get; }

    public int Height { get; }

    public int FramesPerSecond { get; }

    public static bool TryCreate(ILogger logger, out IH264Encoder encoder)
    {
        try
        {
            encoder = new WindowsMediaFoundationH264Encoder(logger);
            return encoder.IsAvailable;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Windows Media Foundation H.264 encoder is unavailable.");
            encoder = new UnavailableH264Encoder();
            return false;
        }
    }

    public EncodedVideoFrame EncodeNv12(ReadOnlySpan<byte> nv12, bool forceKeyFrame)
    {
        if (_transform is null)
        {
            throw new EncoderUnavailableException("H.264 encoder is not available.");
        }

        var expected = Width * Height * 3 / 2;
        if (nv12.Length < expected)
        {
            throw new ArgumentException($"NV12 frame must be {expected} bytes.", nameof(nv12));
        }

        lock (_gate)
        {
            if (forceKeyFrame)
            {
                TryForceKeyFrame();
            }

            ProcessInput(nv12[..expected]);
            var annexB = DrainOutput();
            if (annexB.Length == 0)
            {
                return new EncodedVideoFrame([], forceKeyFrame, Width, Height);
            }

            return new EncodedVideoFrame(annexB, forceKeyFrame || H264AnnexB.ContainsIdr(annexB), Width, Height);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_transform is not null)
            {
                try
                {
                    _transform.ProcessMessage(MFT_MESSAGE_NOTIFY_END_OF_STREAM, nint.Zero);
                    _transform.ProcessMessage(MFT_MESSAGE_COMMAND_FLUSH, nint.Zero);
                }
                catch
                {
                    // ignore
                }
            }

            if (_codecApi is not null)
            {
                Marshal.ReleaseComObject(_codecApi);
                _codecApi = null;
            }

            if (_transform is not null)
            {
                Marshal.ReleaseComObject(_transform);
                _transform = null;
            }
        }
    }

    private void Initialize()
    {
        EnsureMfStarted();
        _transform = CreateH264Transform();
        try
        {
            _codecApi = (ICodecAPI)_transform;
        }
        catch
        {
            _codecApi = null;
        }

        ConfigureTypes();
        TrySetCodec(CODECAPI_AVLowLatencyMode, 1);
        TrySetCodec(CODECAPI_AVEncCommonRateControlMode, 0);
        TrySetCodec(CODECAPI_AVEncCommonMeanBitRate, DefaultBitrate);
        TrySetCodec(CODECAPI_AVEncMPVGOPSize, OutgoingVideoSocketSettings.GopFrames);
        TrySetCodec(CODECAPI_AVEncMPVDefaultBPictureCount, 0);

        _transform.ProcessMessage(MFT_MESSAGE_NOTIFY_BEGIN_STREAMING, nint.Zero);
        _transform.ProcessMessage(MFT_MESSAGE_NOTIFY_START_OF_STREAM, nint.Zero);
        _logger.LogInformation(
            "H.264 encoder ready. engine=MediaFoundation size={Width}x{Height} fps={Fps} bitrate={Bitrate} gop={Gop}",
            Width,
            Height,
            FramesPerSecond,
            DefaultBitrate,
            OutgoingVideoSocketSettings.GopFrames);
    }

    private static readonly Guid IID_IMFTransform = new("bf94c121-5b05-4e6c-bc00-3e5b9f9c0c4a");
    private const uint CLSCTX_INPROC_SERVER = 1;

    private static IMFTransform CreateH264Transform()
    {
        var errors = new List<string>();
        foreach (var activate in EnumerateH264Activates())
        {
            try
            {
                var iid = IID_IMFTransform;
                var hr = activate.ActivateObject(ref iid, out var transformPtr);
                if (hr < 0 || transformPtr == nint.Zero)
                {
                    errors.Add($"ActivateObject=0x{unchecked((uint)hr):X8}");
                    continue;
                }

                try
                {
                    return (IMFTransform)Marshal.GetObjectForIUnknown(transformPtr);
                }
                finally
                {
                    Marshal.Release(transformPtr);
                }
            }
            catch (Exception ex)
            {
                errors.Add(ex.Message);
            }
        }

        foreach (var clsid in DirectEncoderClsids)
        {
            try
            {
                var iid = IID_IMFTransform;
                var copy = clsid;
                var hr = CoCreateInstance(ref copy, nint.Zero, CLSCTX_INPROC_SERVER, ref iid, out var transformPtr);
                if (hr >= 0 && transformPtr != nint.Zero)
                {
                    try
                    {
                        return (IMFTransform)Marshal.GetObjectForIUnknown(transformPtr);
                    }
                    finally
                    {
                        Marshal.Release(transformPtr);
                    }
                }

                errors.Add($"{clsid} CoCreate(IMFTransform)=0x{unchecked((uint)hr):X8}");
            }
            catch (Exception ex)
            {
                errors.Add($"{clsid}: {ex.Message}");
            }
        }

        throw new EncoderUnavailableException(
            "No H.264 Media Foundation encoder MFT could be activated. " + string.Join(" | ", errors));
    }

    private static IReadOnlyList<IMFActivate> EnumerateH264Activates()
    {
        var found = new List<IMFActivate>();
        var info = new MFT_REGISTER_TYPE_INFO
        {
            guidMajorType = MFMediaType_Video,
            guidSubtype = MFVideoFormat_H264
        };
        var infoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<MFT_REGISTER_TYPE_INFO>());
        try
        {
            Marshal.StructureToPtr(info, infoPtr, false);
            const uint flags = 0x1 | 0x4 | 0x10 | 0x40;
            var hr = MFTEnumEx(MFT_CATEGORY_VIDEO_ENCODER, flags, nint.Zero, infoPtr, out var activates, out var count);
            if (hr < 0 || activates == nint.Zero || count == 0)
            {
                return found;
            }

            try
            {
                for (var i = 0; i < count; i++)
                {
                    var activatePtr = Marshal.ReadIntPtr(activates, i * nint.Size);
                    if (activatePtr == nint.Zero)
                    {
                        continue;
                    }

                    found.Add((IMFActivate)Marshal.GetObjectForIUnknown(activatePtr));
                    Marshal.Release(activatePtr);
                }
            }
            finally
            {
                Marshal.FreeCoTaskMem(activates);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(infoPtr);
        }

        return found;
    }

    private static void EnsureMfStarted()
    {
        lock (StartupGate)
        {
            if (_mfStarted)
            {
                return;
            }

            var hr = MFStartup(0x20070, 0);
            if (hr < 0)
            {
                throw new EncoderUnavailableException($"MFStartup failed: 0x{hr:X8}");
            }

            _mfStarted = true;
        }
    }

    private void ConfigureTypes()
    {
        var output = CreateVideoType(MFVideoFormat_H264, Width, Height, FramesPerSecond, DefaultBitrate);
        _transform!.SetOutputType(0, output, 0);

        var input = CreateVideoType(MFVideoFormat_NV12, Width, Height, FramesPerSecond, 0);
        _transform.SetInputType(0, input, 0);
    }

    private void ProcessInput(ReadOnlySpan<byte> nv12)
    {
        var buffer = CreateMemoryBuffer(nv12);
        var duration = 10_000_000 / FramesPerSecond;
        var sample = CreateSample(buffer, _sampleTime, duration);
        _sampleTime += duration;
        try
        {
            var hr = _transform!.ProcessInput(0, sample, 0);
            if (hr < 0)
            {
                throw new EncoderUnavailableException($"ProcessInput failed: 0x{hr:X8}");
            }
        }
        finally
        {
            Marshal.ReleaseComObject(sample);
            Marshal.ReleaseComObject(buffer);
        }
    }

    private byte[] DrainOutput()
    {
        using var gathered = new MemoryStream();
        while (true)
        {
            _transform!.GetOutputStreamInfo(0, out var info);
            var buffer = CreateEmptyBuffer(Math.Max(64 * 1024, (int)info.cbSize));
            var sample = CreateSample(buffer, 0, 0);
            var data = new MFT_OUTPUT_DATA_BUFFER
            {
                dwStreamID = 0,
                pSample = sample,
                dwStatus = 0,
                pEvents = nint.Zero
            };
            var buffers = new[] { data };
            var hr = _transform.ProcessOutput(0, 1, buffers, out _);
            Marshal.ReleaseComObject(buffer);
            if (hr == MF_E_TRANSFORM_NEED_MORE_INPUT)
            {
                Marshal.ReleaseComObject(sample);
                break;
            }

            if (hr < 0)
            {
                Marshal.ReleaseComObject(sample);
                throw new EncoderUnavailableException($"ProcessOutput failed: 0x{hr:X8}");
            }

            sample.ConvertToContiguousBuffer(out var contiguous);
            Marshal.ReleaseComObject(sample);
            contiguous.Lock(out var pointer, out _, out var current);
            try
            {
                var encoded = new byte[current];
                Marshal.Copy(pointer, encoded, 0, current);
                var annexB = H264AnnexB.ToAnnexB(encoded);
                gathered.Write(annexB, 0, annexB.Length);
            }
            finally
            {
                contiguous.Unlock();
                Marshal.ReleaseComObject(contiguous);
            }
        }

        return gathered.ToArray();
    }

    private void TryForceKeyFrame()
    {
        TrySetCodec(CODECAPI_AVEncVideoForceKeyFrame, 1);
    }

    private void TrySetCodec(Guid api, int value)
    {
        if (_codecApi is null)
        {
            return;
        }

        try
        {
            var variant = new VARIANT { vt = 3, lVal = value };
            _codecApi.SetValue(ref api, ref variant);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Codec API {Api} was not applied.", api);
        }
    }

    private static IMFMediaType CreateVideoType(Guid subtype, int width, int height, int fps, int bitrate)
    {
        var hr = MFCreateMediaType(out var mediaType);
        if (hr < 0)
        {
            throw new EncoderUnavailableException($"MFCreateMediaType failed: 0x{hr:X8}");
        }

        var majorKey = MF_MT_MAJOR_TYPE;
        var video = MFMediaType_Video;
        mediaType.SetGUID(ref majorKey, ref video);

        var subKey = MF_MT_SUBTYPE;
        mediaType.SetGUID(ref subKey, ref subtype);

        var frameSize = MF_MT_FRAME_SIZE;
        mediaType.SetUINT64(ref frameSize, Pack(width, height));

        var frameRate = MF_MT_FRAME_RATE;
        mediaType.SetUINT64(ref frameRate, Pack(fps, 1));

        var par = MF_MT_PIXEL_ASPECT_RATIO;
        mediaType.SetUINT64(ref par, Pack(1, 1));

        var interlace = MF_MT_INTERLACE_MODE;
        mediaType.SetUINT32(ref interlace, 2);

        if (bitrate > 0)
        {
            var avgBitrate = MF_MT_AVG_BITRATE;
            mediaType.SetUINT32(ref avgBitrate, (uint)bitrate);
            var profile = MF_MT_MPEG2_PROFILE;
            mediaType.SetUINT32(ref profile, 66);
        }

        return mediaType;
    }

    private static IMFMediaBuffer CreateMemoryBuffer(ReadOnlySpan<byte> data)
    {
        MFCreateMemoryBuffer(data.Length, out var buffer);
        buffer.Lock(out var pointer, out _, out _);
        try
        {
            Marshal.Copy(data.ToArray(), 0, pointer, data.Length);
            buffer.SetCurrentLength(data.Length);
        }
        finally
        {
            buffer.Unlock();
        }

        return buffer;
    }

    private static IMFMediaBuffer CreateEmptyBuffer(int size)
    {
        MFCreateMemoryBuffer(size, out var buffer);
        return buffer;
    }

    private static IMFSample CreateSample(IMFMediaBuffer buffer, long timeHns, int durationHns)
    {
        MFCreateSample(out var sample);
        sample.AddBuffer(buffer);
        if (timeHns > 0)
        {
            sample.SetSampleTime(timeHns);
        }

        if (durationHns > 0)
        {
            sample.SetSampleDuration(durationHns);
        }

        return sample;
    }

    private static ulong Pack(int high, int low) => ((ulong)(uint)high << 32) | (uint)low;

    public static readonly Guid CLSID_CMSH264EncoderMFT = new("6ca50344-051a-4ded-9779-a43305165e35");
    public static readonly Guid CLSID_CMSH264EncoderMFT_Legacy = new("6ca50344-051a-4ded-9779-a43305165d37");
    private static readonly Guid[] DirectEncoderClsids =
    [
        new("4BE8D3C0-0515-4A37-AD55-E4BAE19AF471"), // Intel Quick Sync H.264
        CLSID_CMSH264EncoderMFT,
        CLSID_CMSH264EncoderMFT_Legacy
    ];
    private static readonly Guid MFT_CATEGORY_VIDEO_ENCODER = new("f79eac7d-e545-4387-bdee-d647d7bde52a");
    private static readonly Guid MFMediaType_Video = new("73646976-0000-0010-8000-00aa00389b71");
    private static readonly Guid MFVideoFormat_NV12 = new("3231564e-0000-0010-8000-00aa00389b71");
    private static readonly Guid MFVideoFormat_H264 = new("34363248-0000-0010-8000-00aa00389b71");
    private static readonly Guid MF_MT_MAJOR_TYPE = new("48eba18e-8d85-473e-9e0c-0596d7df49a1");
    private static readonly Guid MF_MT_SUBTYPE = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid MF_MT_FRAME_SIZE = new("1652c33d-d6b2-4012-b834-72030849a37d");
    private static readonly Guid MF_MT_FRAME_RATE = new("c459a2e8-3ea5-45e2-8e9b-eb765a8550c3");
    private static readonly Guid MF_MT_PIXEL_ASPECT_RATIO = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
    private static readonly Guid MF_MT_INTERLACE_MODE = new("e2724bb8-fc52-4553-8ac5-ae5ccae77d1a");
    private static readonly Guid MF_MT_AVG_BITRATE = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
    private static readonly Guid MF_MT_MPEG2_PROFILE = new("ad76a80b-2d5c-4e0b-b375-64e520137036");
    private static readonly Guid CODECAPI_AVEncVideoForceKeyFrame = new("398c1b98-8208-4a71-9cf9-3a724f96ceb7");
    private static readonly Guid CODECAPI_AVEncCommonRateControlMode = new("1c0608e9-370c-4710-8a58-cb6181c42423");
    private static readonly Guid CODECAPI_AVEncCommonMeanBitRate = new("f7222374-2144-4485-8ba0-98501e0042b7");
    private static readonly Guid CODECAPI_AVEncMPVGOPSize = new("95f31b26-95a4-41aa-9303-246a7fc3e3d3");
    private static readonly Guid CODECAPI_AVEncMPVDefaultBPictureCount = new("8d390aac-dc5c-4200-b57f-814d04babab2");
    private static readonly Guid CODECAPI_AVLowLatencyMode = new("9c27891a-ed7a-40e1-88e8-b22727a024ee");

    private const int MFT_MESSAGE_COMMAND_FLUSH = 0;
    private const int MFT_MESSAGE_NOTIFY_BEGIN_STREAMING = 0x10000000;
    private const int MFT_MESSAGE_NOTIFY_END_OF_STREAM = 0x10000002;
    private const int MFT_MESSAGE_NOTIFY_START_OF_STREAM = 0x10000003;
    private const int MF_E_TRANSFORM_NEED_MORE_INPUT = unchecked((int)0xC00D6D72);

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(ref Guid rclsid, nint pUnkOuter, uint dwClsContext, ref Guid riid, out nint ppv);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFStartup(int version, int flags);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFTEnumEx(
        Guid guidCategory,
        uint Flags,
        nint pInputType,
        nint pOutputType,
        out nint pppMFTActivate,
        out uint pcMFTActivate);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateMediaType(out IMFMediaType ppMFType);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateMemoryBuffer(int cbMaxLength, out IMFMediaBuffer ppBuffer);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateSample(out IMFSample ppIMFSample);
}

public sealed class UnavailableH264Encoder : IH264Encoder
{
    public bool IsAvailable => false;
    public int Width => OutgoingVideoSocketSettings.Width;
    public int Height => OutgoingVideoSocketSettings.Height;
    public int FramesPerSecond => OutgoingVideoSocketSettings.FramesPerSecond;
    public bool Disposed { get; private set; }

    public EncodedVideoFrame EncodeNv12(ReadOnlySpan<byte> nv12, bool forceKeyFrame)
        => throw new EncoderUnavailableException("H.264 encoder is not available.");

    public void Dispose() => Disposed = true;
}

[ComImport]
[Guid("7FEE9E9A-4A89-47a6-912C-AB2CA48639CB")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFActivate
{
    void GetItem(ref Guid guidKey, IntPtr pValue);
    void GetItemType(ref Guid guidKey, out uint pType);
    void CompareItem(ref Guid guidKey, IntPtr Value, out int pbResult);
    void Compare(IntPtr pTheirs, uint matchType, out int pbResult);
    void GetUINT32(ref Guid guidKey, out uint punValue);
    void GetUINT64(ref Guid guidKey, out ulong punValue);
    void GetDouble(ref Guid guidKey, out double pfValue);
    void GetGUID(ref Guid guidKey, out Guid pguidValue);
    void GetStringLength(ref Guid guidKey, out uint pcchLength);
    void GetString(ref Guid guidKey, IntPtr pwszValue, uint cchBufSize, out uint pcchLength);
    void GetAllocatedString(ref Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
    void GetBlobSize(ref Guid guidKey, out uint pcbBlobSize);
    void GetBlob(ref Guid guidKey, IntPtr pBuf, uint cbBufSize, out uint pcbBlobSize);
    void GetAllocatedBlob(ref Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
    void GetUnknown(ref Guid guidKey, ref Guid riid, out IntPtr ppv);
    void SetItem(ref Guid guidKey, IntPtr Value);
    void DeleteItem(ref Guid guidKey);
    void DeleteAllItems();
    void SetUINT32(ref Guid guidKey, uint unValue);
    void SetUINT64(ref Guid guidKey, ulong unValue);
    void SetDouble(ref Guid guidKey, double fValue);
    void SetGUID(ref Guid guidKey, ref Guid guidValue);
    void SetString(ref Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
    void SetBlob(ref Guid guidKey, IntPtr pBuf, uint cbBufSize);
    void SetUnknown(ref Guid guidKey, [MarshalAs(UnmanagedType.IUnknown)] object pUnknown);
    void LockStore();
    void UnlockStore();
    void GetCount(out uint pcItems);
    void GetItemByIndex(uint unIndex, out Guid pguidKey, IntPtr pValue);
    void CopyAllItems(IntPtr pDest);
    [PreserveSig] int ActivateObject(ref Guid riid, out IntPtr ppv);
    [PreserveSig] int ShutdownObject();
    [PreserveSig] int DetachObject();
}

[ComImport]
[Guid("bf94c121-5b05-4e6c-bc00-3e5b9f9c0c4a")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFTransform
{
    void GetStreamLimits(out uint pdwInputMinimum, out uint pdwInputMaximum, out uint pdwOutputMinimum, out uint pdwOutputMaximum);
    void GetStreamCount(out uint pcInputStreams, out uint pcOutputStreams);
    [PreserveSig] int GetStreamIDs(uint dwInputIDArraySize, IntPtr pdwInputIDs, uint dwOutputIDArraySize, IntPtr pdwOutputIDs);
    void GetInputStreamInfo(uint dwInputStreamID, out MFT_INPUT_STREAM_INFO pStreamInfo);
    void GetOutputStreamInfo(uint dwOutputStreamID, out MFT_OUTPUT_STREAM_INFO pStreamInfo);
    [PreserveSig] int GetAttributes(out IntPtr pAttributes);
    [PreserveSig] int GetInputStreamAttributes(uint dwInputStreamID, out IntPtr pAttributes);
    [PreserveSig] int GetOutputStreamAttributes(uint dwOutputStreamID, out IntPtr pAttributes);
    [PreserveSig] int DeleteInputStream(uint dwStreamID);
    [PreserveSig] int AddInputStreams(uint cStreams, IntPtr adwStreamIDs);
    [PreserveSig] int GetInputAvailableType(uint dwInputStreamID, uint dwTypeIndex, out IMFMediaType ppType);
    [PreserveSig] int GetOutputAvailableType(uint dwOutputStreamID, uint dwTypeIndex, out IMFMediaType ppType);
    void SetInputType(uint dwInputStreamID, IMFMediaType pType, uint dwFlags);
    void SetOutputType(uint dwOutputStreamID, IMFMediaType pType, uint dwFlags);
    void GetInputCurrentType(uint dwInputStreamID, out IMFMediaType ppType);
    void GetOutputCurrentType(uint dwOutputStreamID, out IMFMediaType ppType);
    void GetInputStatus(uint dwInputStreamID, out uint pdwFlags);
    void GetOutputStatus(out uint pdwFlags);
    [PreserveSig] int SetOutputBounds(long hnsLowerBound, long hnsUpperBound);
    [PreserveSig] int ProcessEvent(uint dwInputStreamID, IntPtr pEvent);
    void ProcessMessage(int eMessage, nint ulParam);
    [PreserveSig] int ProcessInput(uint dwInputStreamID, IMFSample pSample, uint dwFlags);
    [PreserveSig] int ProcessOutput(uint dwFlags, uint cOutputBufferCount, [In, Out] MFT_OUTPUT_DATA_BUFFER[] pOutputSamples, out uint pdwStatus);
}

[ComImport]
[Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFMediaType
{
    void GetItem(ref Guid guidKey, IntPtr pValue);
    void GetItemType(ref Guid guidKey, out uint pType);
    void CompareItem(ref Guid guidKey, IntPtr Value, out int pbResult);
    void Compare(IntPtr pTheirs, uint matchType, out int pbResult);
    void GetUINT32(ref Guid guidKey, out uint punValue);
    void GetUINT64(ref Guid guidKey, out ulong punValue);
    void GetDouble(ref Guid guidKey, out double pfValue);
    void GetGUID(ref Guid guidKey, out Guid pguidValue);
    void GetStringLength(ref Guid guidKey, out uint pcchLength);
    void GetString(ref Guid guidKey, IntPtr pwszValue, uint cchBufSize, out uint pcchLength);
    void GetAllocatedString(ref Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
    void GetBlobSize(ref Guid guidKey, out uint pcbBlobSize);
    void GetBlob(ref Guid guidKey, IntPtr pBuf, uint cbBufSize, out uint pcbBlobSize);
    void GetAllocatedBlob(ref Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
    void GetUnknown(ref Guid guidKey, ref Guid riid, out IntPtr ppv);
    void SetItem(ref Guid guidKey, IntPtr Value);
    void DeleteItem(ref Guid guidKey);
    void DeleteAllItems();
    void SetUINT32(ref Guid guidKey, uint unValue);
    void SetUINT64(ref Guid guidKey, ulong unValue);
    void SetDouble(ref Guid guidKey, double fValue);
    void SetGUID(ref Guid guidKey, ref Guid guidValue);
    void SetString(ref Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
    void SetBlob(ref Guid guidKey, IntPtr pBuf, uint cbBufSize);
    void SetUnknown(ref Guid guidKey, [MarshalAs(UnmanagedType.IUnknown)] object pUnknown);
    void LockStore();
    void UnlockStore();
    void GetCount(out uint pcItems);
    void GetItemByIndex(uint unIndex, out Guid pguidKey, IntPtr pValue);
    void CopyAllItems(IntPtr pDest);
    void GetMajorType(out Guid pguidMajorType);
    void IsCompressedFormat(out int pfCompressed);
    void IsEqual(IMFMediaType pIMediaType, out uint pdwFlags);
    void GetRepresentation(Guid guidRepresentation, out IntPtr ppvRepresentation);
    void FreeRepresentation(Guid guidRepresentation, IntPtr pvRepresentation);
}

[ComImport]
[Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFSample
{
    void GetItem(ref Guid guidKey, IntPtr pValue);
    void GetItemType(ref Guid guidKey, out uint pType);
    void CompareItem(ref Guid guidKey, IntPtr Value, out int pbResult);
    void Compare(IntPtr pTheirs, uint matchType, out int pbResult);
    void GetUINT32(ref Guid guidKey, out uint punValue);
    void GetUINT64(ref Guid guidKey, out ulong punValue);
    void GetDouble(ref Guid guidKey, out double pfValue);
    void GetGUID(ref Guid guidKey, out Guid pguidValue);
    void GetStringLength(ref Guid guidKey, out uint pcchLength);
    void GetString(ref Guid guidKey, IntPtr pwszValue, uint cchBufSize, out uint pcchLength);
    void GetAllocatedString(ref Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
    void GetBlobSize(ref Guid guidKey, out uint pcbBlobSize);
    void GetBlob(ref Guid guidKey, IntPtr pBuf, uint cbBufSize, out uint pcbBlobSize);
    void GetAllocatedBlob(ref Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
    void GetUnknown(ref Guid guidKey, ref Guid riid, out IntPtr ppv);
    void SetItem(ref Guid guidKey, IntPtr Value);
    void DeleteItem(ref Guid guidKey);
    void DeleteAllItems();
    void SetUINT32(ref Guid guidKey, uint unValue);
    void SetUINT64(ref Guid guidKey, ulong unValue);
    void SetDouble(ref Guid guidKey, double fValue);
    void SetGUID(ref Guid guidKey, ref Guid guidValue);
    void SetString(ref Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
    void SetBlob(ref Guid guidKey, IntPtr pBuf, uint cbBufSize);
    void SetUnknown(ref Guid guidKey, [MarshalAs(UnmanagedType.IUnknown)] object pUnknown);
    void LockStore();
    void UnlockStore();
    void GetCount(out uint pcItems);
    void GetItemByIndex(uint unIndex, out Guid pguidKey, IntPtr pValue);
    void CopyAllItems(IntPtr pDest);
    void GetSampleFlags(out uint pdwSampleFlags);
    void SetSampleFlags(uint dwSampleFlags);
    void GetSampleTime(out long phnsSampleTime);
    void SetSampleTime(long hnsSampleTime);
    void GetSampleDuration(out long phnsSampleDuration);
    void SetSampleDuration(long hnsSampleDuration);
    void GetBufferCount(out uint pdwBufferCount);
    void GetBufferByIndex(uint dwIndex, out IMFMediaBuffer ppBuffer);
    void ConvertToContiguousBuffer(out IMFMediaBuffer ppBuffer);
    void AddBuffer(IMFMediaBuffer pBuffer);
    void RemoveBufferByIndex(uint dwIndex);
    void RemoveAllBuffers();
    void GetTotalLength(out uint pcbTotalLength);
    void CopyToBuffer(IMFMediaBuffer pBuffer);
}

[ComImport]
[Guid("045fa593-8799-42b8-bc8d-8968c6453507")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFMediaBuffer
{
    void Lock(out IntPtr ppbBuffer, out int pcbMaxLength, out int pcbCurrentLength);
    void Unlock();
    void GetCurrentLength(out int pcbCurrentLength);
    void SetCurrentLength(int cbCurrentLength);
    void GetMaxLength(out int pcbMaxLength);
}

[ComImport]
[Guid("901db4c7-31ce-41a2-85dc-8fa0bf41b8da")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ICodecAPI
{
    void IsSupported(ref Guid Api);
    void IsModifiable(ref Guid Api);
    void GetParameterRange(ref Guid Api, out VARIANT ValueMin, out VARIANT ValueMax, out VARIANT SteppingDelta);
    void GetParameterValues(ref Guid Api, out IntPtr Values, out uint ValuesCount);
    void GetDefaultValue(ref Guid Api, out VARIANT Value);
    void GetValue(ref Guid Api, out VARIANT Value);
    void SetValue(ref Guid Api, ref VARIANT Value);
}

[StructLayout(LayoutKind.Sequential)]
internal struct MFT_REGISTER_TYPE_INFO
{
    public Guid guidMajorType;
    public Guid guidSubtype;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MFT_INPUT_STREAM_INFO
{
    public long hnsMaxLatency;
    public uint dwFlags;
    public uint cbSize;
    public uint cbMaxLookahead;
    public uint cbAlignment;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MFT_OUTPUT_STREAM_INFO
{
    public uint dwFlags;
    public uint cbSize;
    public uint cbAlignment;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MFT_OUTPUT_DATA_BUFFER
{
    public uint dwStreamID;
    public IMFSample pSample;
    public uint dwStatus;
    public nint pEvents;
}

[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct VARIANT
{
    [FieldOffset(0)] public ushort vt;
    [FieldOffset(8)] public int lVal;
}
