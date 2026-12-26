using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace WaveBridge;

/// <summary>
/// Source of PC system audio that is streamed to the phone (PC -> Phone / Duplex).
/// </summary>
internal interface ILoopbackSource : IDisposable
{
    WaveFormat WaveFormat { get; }

    /// <summary>Human readable name of what is captured.</summary>
    string DisplayName { get; }

    /// <summary>Raised on the capture thread with (buffer, byteCount).</summary>
    event Action<byte[], int>? DataAvailable;

    /// <summary>Raised when capture stops (null = normal stop).</summary>
    event Action<Exception?>? Stopped;

    void Start();
    void Stop();
}

/// <summary>
/// Classic WASAPI loopback of one render endpoint with a short (20 ms) buffer,
/// so packets are small and regular instead of ~50 ms bursts (NAudio default 100 ms buffer).
/// NOTE: captures EVERYTHING the device plays, including WaveBridge's own playback.
/// </summary>
internal sealed class DeviceLoopbackSource : ILoopbackSource
{
    private sealed class LowLatencyLoopbackCapture : WasapiCapture
    {
        public LowLatencyLoopbackCapture(MMDevice device, int bufferMs)
            : base(device, false, bufferMs)
        {
        }

        protected override AudioClientStreamFlags GetAudioClientStreamFlags()
            => AudioClientStreamFlags.Loopback | base.GetAudioClientStreamFlags();
    }

    private readonly MMDevice _device;
    private readonly WasapiCapture _capture;

    public event Action<byte[], int>? DataAvailable;
    public event Action<Exception?>? Stopped;

    /// <summary>Takes ownership of <paramref name="device"/>.</summary>
    public DeviceLoopbackSource(MMDevice device)
    {
        _device = device;
        DisplayName = device.FriendlyName;
        try
        {
            _capture = new LowLatencyLoopbackCapture(_device, 20);
        }
        catch
        {
            _capture = new WasapiLoopbackCapture(_device);
        }

        _capture.DataAvailable += (_, e) =>
        {
            if (e.BytesRecorded > 0) DataAvailable?.Invoke(e.Buffer, e.BytesRecorded);
        };
        _capture.RecordingStopped += (_, e) => Stopped?.Invoke(e.Exception);
    }

    public WaveFormat WaveFormat => _capture.WaveFormat;

    public string DisplayName { get; }

    public void Start() => _capture.StartRecording();

    public void Stop()
    {
        try { _capture.StopRecording(); } catch { }
    }

    public void Dispose()
    {
        Stop();
        try { _capture.Dispose(); } catch { }
        try { _device.Dispose(); } catch { }
    }
}

/// <summary>
/// Windows process-loopback capture (Windows 10 build 20348+ / Windows 11) that captures all
/// system audio EXCEPT the WaveBridge process tree. Used in duplex mode so the phone audio we
/// play on the PC speakers is not captured again and echoed back to the phone.
/// Output format is fixed: 48 kHz / 16-bit / stereo PCM (Windows converts for us).
/// </summary>
internal sealed class ProcessLoopbackSource : ILoopbackSource
{
    public const int OutSampleRate = 48000;
    public const int OutChannels = 2;

    private const string VirtualProcessLoopbackDevice = "VAD\\Process_Loopback";
    private const ushort VT_BLOB = 65;
    private const int AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK = 1;
    private const int PROCESS_LOOPBACK_MODE_EXCLUDE_TARGET_PROCESS_TREE = 1;
    private const uint AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
    private const uint AUDCLNT_STREAMFLAGS_EVENTCALLBACK = 0x00040000;
    private const uint AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY = 0x08000000;
    private const uint AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM = 0x80000000;
    private const uint AUDCLNT_BUFFERFLAGS_SILENT = 0x2;

    private static readonly Guid IID_IAudioClient = new("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
    private static readonly Guid IID_IAudioCaptureClient = new("C8ADBD64-E71E-48a0-A4DE-185C395CD317");

    private readonly IAudioClient _audioClient;
    private readonly IAudioCaptureClient _captureClient;
    private readonly AutoResetEvent _sampleReady = new(false);
    private Thread? _thread;
    private volatile bool _stopRequested;
    private bool _disposed;

    public event Action<byte[], int>? DataAvailable;
    public event Action<Exception?>? Stopped;

    public WaveFormat WaveFormat { get; } = new(OutSampleRate, 16, OutChannels);

    public string DisplayName { get; }

    private ProcessLoopbackSource(IAudioClient audioClient, IAudioCaptureClient captureClient, string displayName)
    {
        _audioClient = audioClient;
        _captureClient = captureClient;
        DisplayName = displayName;
    }

    /// <summary>
    /// Tries to create a capture that excludes the current process. Returns null when the OS
    /// does not support process loopback (caller should fall back to <see cref="DeviceLoopbackSource"/>).
    /// </summary>
    public static ProcessLoopbackSource? TryCreateExcludingCurrentProcess(string displayName, out string? error)
    {
        error = null;
        // Process loopback requires Windows 10 build 20348 or later.
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348))
        {
            error = "系统版本过低，不支持进程级回环";
            return null;
        }

        IntPtr paramsPtr = IntPtr.Zero;
        IntPtr propPtr = IntPtr.Zero;
        IntPtr fmtPtr = IntPtr.Zero;
        try
        {
            var activationParams = new AudioClientActivationParams
            {
                ActivationType = AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK,
                TargetProcessId = (uint)Environment.ProcessId,
                ProcessLoopbackMode = PROCESS_LOOPBACK_MODE_EXCLUDE_TARGET_PROCESS_TREE
            };
            paramsPtr = Marshal.AllocHGlobal(Marshal.SizeOf<AudioClientActivationParams>());
            Marshal.StructureToPtr(activationParams, paramsPtr, false);

            var prop = new PropVariantBlob
            {
                vt = VT_BLOB,
                cbSize = (uint)Marshal.SizeOf<AudioClientActivationParams>(),
                pBlobData = paramsPtr
            };
            propPtr = Marshal.AllocHGlobal(Marshal.SizeOf<PropVariantBlob>());
            Marshal.StructureToPtr(prop, propPtr, false);

            var handler = new ActivationCompletionHandler();
            int hr = ActivateAudioInterfaceAsync(
                VirtualProcessLoopbackDevice,
                IID_IAudioClient,
                propPtr,
                handler,
                out var operation);
            if (hr < 0)
            {
                error = $"ActivateAudioInterfaceAsync 失败 (0x{hr:X8})";
                return null;
            }

            if (!handler.Completed.Wait(TimeSpan.FromSeconds(5)))
            {
                error = "进程回环激活超时";
                return null;
            }

            operation.GetActivateResult(out int activateHr, out object? activated);
            GC.KeepAlive(operation);
            if (activateHr < 0 || activated is not IAudioClient audioClient)
            {
                error = $"进程回环激活失败 (0x{activateHr:X8})";
                return null;
            }

            var fmt = new WaveFormatEx
            {
                wFormatTag = 1, // WAVE_FORMAT_PCM
                nChannels = OutChannels,
                nSamplesPerSec = OutSampleRate,
                wBitsPerSample = 16,
                nBlockAlign = OutChannels * 2,
                nAvgBytesPerSec = OutSampleRate * OutChannels * 2,
                cbSize = 0
            };
            fmtPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WaveFormatEx>());
            Marshal.StructureToPtr(fmt, fmtPtr, false);

            const long bufferDuration100ns = 100 * 10_000; // 100 ms ring, events every device period (~10 ms)
            hr = audioClient.Initialize(
                0, // AUDCLNT_SHAREMODE_SHARED
                AUDCLNT_STREAMFLAGS_LOOPBACK | AUDCLNT_STREAMFLAGS_EVENTCALLBACK |
                AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM | AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY,
                bufferDuration100ns,
                0,
                fmtPtr,
                IntPtr.Zero);
            if (hr < 0)
            {
                error = $"IAudioClient.Initialize 失败 (0x{hr:X8})";
                Marshal.ReleaseComObject(audioClient);
                return null;
            }

            Guid iidCapture = IID_IAudioCaptureClient;
            hr = audioClient.GetService(ref iidCapture, out object? captureObj);
            if (hr < 0 || captureObj is not IAudioCaptureClient captureClient)
            {
                error = $"IAudioCaptureClient 获取失败 (0x{hr:X8})";
                Marshal.ReleaseComObject(audioClient);
                return null;
            }

            var source = new ProcessLoopbackSource(audioClient, captureClient, displayName);
            hr = audioClient.SetEventHandle(source._sampleReady.SafeWaitHandle.DangerousGetHandle());
            if (hr < 0)
            {
                error = $"SetEventHandle 失败 (0x{hr:X8})";
                source.Dispose();
                return null;
            }
            return source;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return null;
        }
        finally
        {
            if (fmtPtr != IntPtr.Zero) Marshal.FreeHGlobal(fmtPtr);
            if (propPtr != IntPtr.Zero) Marshal.FreeHGlobal(propPtr);
            if (paramsPtr != IntPtr.Zero) Marshal.FreeHGlobal(paramsPtr);
        }
    }

    public void Start()
    {
        if (_thread != null) return;
        _stopRequested = false;
        int hr = _audioClient.Start();
        if (hr < 0) throw new COMException("IAudioClient.Start 失败", hr);

        _thread = new Thread(CaptureThread)
        {
            IsBackground = true,
            Name = "WaveBridge-ProcessLoopback",
            Priority = ThreadPriority.AboveNormal
        };
        _thread.Start();
    }

    public void Stop()
    {
        _stopRequested = true;
        try { _sampleReady.Set(); } catch { }
        var t = _thread;
        if (t != null && t != Thread.CurrentThread)
        {
            t.Join(1000);
        }
        _thread = null;
    }

    private void CaptureThread()
    {
        Exception? failure = null;
        byte[] buffer = new byte[OutSampleRate * OutChannels * 2 / 10]; // 100 ms
        int bytesPerFrame = OutChannels * 2;
        try
        {
            while (!_stopRequested)
            {
                _sampleReady.WaitOne(200);
                if (_stopRequested) break;

                while (!_stopRequested)
                {
                    int hr = _captureClient.GetNextPacketSize(out uint packetFrames);
                    if (hr < 0) throw new COMException("GetNextPacketSize 失败", hr);
                    if (packetFrames == 0) break;

                    hr = _captureClient.GetBuffer(out IntPtr data, out uint frames, out uint flags, out _, out _);
                    if (hr < 0) throw new COMException("GetBuffer 失败", hr);

                    int bytes = (int)frames * bytesPerFrame;
                    if (bytes > buffer.Length) buffer = new byte[bytes];
                    if ((flags & AUDCLNT_BUFFERFLAGS_SILENT) != 0 || data == IntPtr.Zero)
                    {
                        Array.Clear(buffer, 0, bytes);
                    }
                    else
                    {
                        Marshal.Copy(data, buffer, 0, bytes);
                    }
                    _captureClient.ReleaseBuffer(frames);

                    if (bytes > 0) DataAvailable?.Invoke(buffer, bytes);
                }
            }
        }
        catch (Exception ex)
        {
            failure = ex;
        }
        finally
        {
            try { _audioClient.Stop(); } catch { }
            Stopped?.Invoke(failure);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        try { Marshal.ReleaseComObject(_captureClient); } catch { }
        try { Marshal.ReleaseComObject(_audioClient); } catch { }
        _sampleReady.Dispose();
    }

    // ---------------------------------------------------------------------
    // Interop
    // ---------------------------------------------------------------------

    [DllImport("Mmdevapi.dll", ExactSpelling = true, PreserveSig = true)]
    private static extern int ActivateAudioInterfaceAsync(
        [MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath,
        [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        IntPtr activationParams,
        IActivateAudioInterfaceCompletionHandler completionHandler,
        out IActivateAudioInterfaceAsyncOperation activationOperation);

    [StructLayout(LayoutKind.Sequential)]
    private struct AudioClientActivationParams
    {
        public int ActivationType;
        public uint TargetProcessId;
        public int ProcessLoopbackMode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariantBlob
    {
        public ushort vt;
        public ushort wReserved1;
        public ushort wReserved2;
        public ushort wReserved3;
        public uint cbSize;
        public IntPtr pBlobData;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormatEx
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public uint nSamplesPerSec;
        public uint nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, uint streamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr audioSessionGuid);
        [PreserveSig] int GetBufferSize(out uint bufferFrames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint paddingFrames);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr pFormat, out IntPtr closestMatch);
        [PreserveSig] int GetMixFormat(out IntPtr deviceFormat);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr eventHandle);
        [PreserveSig] int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object? service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint numFramesToRead, out uint flags, out ulong devicePosition, out ulong qpcPosition);
        [PreserveSig] int ReleaseBuffer(uint numFramesRead);
        [PreserveSig] int GetNextPacketSize(out uint numFramesInNextPacket);
    }
}

// COM types implemented/consumed across the CCW boundary must be public & COM-visible.
[ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IActivateAudioInterfaceCompletionHandler
{
    void ActivateCompleted(IActivateAudioInterfaceAsyncOperation activateOperation);
}

[ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IActivateAudioInterfaceAsyncOperation
{
    void GetActivateResult(out int activateResult, [MarshalAs(UnmanagedType.IUnknown)] out object? activatedInterface);
}

[ComImport, Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IAgileObject
{
}

[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
public sealed class ActivationCompletionHandler : IActivateAudioInterfaceCompletionHandler, IAgileObject
{
    public readonly ManualResetEventSlim Completed = new(false);

    public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation activateOperation)
    {
        Completed.Set();
    }
}
