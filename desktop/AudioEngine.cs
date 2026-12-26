using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Windows.Media;
using Windows.Media.Playback;

namespace WaveBridge;

// Media keys forwarded to the phone, see PROTOCOL.md.
public enum PlaybackCommand : byte
{
    PlayPause = 1,
    Next = 2,
    Previous = 3
}

public sealed record AudioTelemetry(
    bool IsListening,
    bool IsConnected,
    TransferMode Mode,
    bool PhoneCaptureReady,
    bool EchoIsolated,
    bool IsPlaying,
    string StatusText,
    string ClientIp,
    string PeerName,
    string PeerVersion,
    string CaptureSource,
    int RxSampleRate,
    int RxChannels,
    int BufferMs,
    double BitrateKbps,
    TimeSpan SessionDuration,
    float Volume,
    bool Muted,
    LatencyPreset LatencyMode,
    string? LastError);

/// <summary>
/// One persistent TCP session per phone (protocol v3). The transfer mode can be switched by either
/// side at any time; the PC is the authority and echoes every change back as a STATE frame so both
/// UIs always show the same mode. The selected sound card is used both for playing phone audio and
/// for the loopback capture that is streamed to the phone.
/// </summary>
public sealed class AudioEngine : IDisposable
{
    public const int ListenPort = 38651;
    private const string Magic = "WAVEBRIDGE/3";
    private const int MaxFrameBytes = 1024 * 1024;
    private const int ReadTimeoutMs = 6000;
    private const int PingIntervalMs = 1000;

    private const byte FrameAudio = 1;
    private const byte FrameMode = 2;
    private const byte FrameState = 3;
    private const byte FrameMedia = 4;
    private const byte FrameCapture = 5;
    private const byte FramePing = 6;
    private const byte FramePeerInfo = 7;
    private const byte FrameConfig = 8;
    private const byte FramePlaybackState = 9;

    private sealed class Session
    {
        public Session(TcpClient client, NetworkStream stream, string remoteIp, CancellationTokenSource cts)
        {
            Client = client;
            Stream = stream;
            RemoteIp = remoteIp;
            Cts = cts;
        }

        public TcpClient Client { get; }
        public NetworkStream Stream { get; }
        public string RemoteIp { get; }
        public CancellationTokenSource Cts { get; }
        public object WriteLock { get; } = new();
        public object ModeLock { get; } = new();
        public object LoopbackLock { get; } = new();

        public volatile int Mode;
        public volatile bool PhoneCaptureReady;
        public volatile string PeerName = string.Empty;
        public volatile string PeerVersion = string.Empty;
        public long LastSendTs = Stopwatch.GetTimestamp();

        public ILoopbackSource? Loopback;
        public string? LoopbackDeviceId;
        public volatile bool EchoIsolated;
        public volatile string CaptureName = string.Empty;

        public void Cancel()
        {
            try { Cts.Cancel(); } catch { }
            try { Client.Close(); } catch { }
        }
    }

    private readonly AppSettings _settings;
    private readonly CancellationTokenSource _shutdownCts = new();
    private readonly TcpListener _listener;
    private readonly object _audioLock = new();
    private readonly object _sessionLock = new();
    private readonly AudioDeviceWatcher _deviceWatcher = new();

    private readonly MediaPlayer _smtcPlayer = new();
    private readonly SystemMediaTransportControls _smtc;

    private readonly SpectrumAnalyzer _rxAnalyzer = new();
    private readonly SpectrumAnalyzer _txAnalyzer = new();
    private readonly float[] _txScratch = new float[SpectrumAnalyzer.Bands];

    private Session? _session;

    // Playback of phone audio (guarded by _audioLock)
    private WasapiOut? _output;
    private MMDevice? _outputDevice;
    private BufferedWaveProvider? _buffer;

    // Live audio controls (hot-path volatile reads)
    private volatile float _volume;
    private volatile bool _muted;
    private volatile int _latencyPreset;
    private volatile string? _deviceId;

    // Live telemetry
    private volatile bool _isListening;
    private volatile bool _isConnected;
    private volatile bool _isPlaying;
    private volatile int _peerPlaybackHint = -1; // -1 = unknown, 0 = paused, 1 = playing
    private long _lastPhoneSignalTs;
    private int _consecutiveActiveFrames;
    private long _manualToggleTs;
    private volatile bool _manualToggleTarget;
    private volatile string? _listenError;
    private volatile string? _lastError;
    private volatile int _rxSampleRate = 48000;
    private volatile int _rxChannels = 2;
    private long _sessionStartTimestamp;
    private long _bytesSinceRateMark;
    private long _rateMarkTimestamp = Stopwatch.GetTimestamp();
    private double _smoothedBitrateKbps;
    private int _rebuildScheduled;

    private Task? _acceptTask;
    private bool _disposed;

    public event Action? StateChanged;

    /// <summary>Sound cards were added/removed or the system default changed.</summary>
    public event Action? DevicesChanged;

    public AudioEngine(AppSettings settings)
    {
        _settings = settings;
        _volume = Math.Clamp(settings.Volume, 0f, 1.0f);
        _muted = settings.Muted;
        _latencyPreset = (int)settings.LatencyMode;
        _deviceId = string.IsNullOrWhiteSpace(settings.AudioDeviceId) ? null : settings.AudioDeviceId;

        _smtcPlayer.CommandManager.IsEnabled = false;
        _smtc = _smtcPlayer.SystemMediaTransportControls;
        _smtc.IsPlayEnabled = true;
        _smtc.IsPauseEnabled = true;
        _smtc.IsNextEnabled = true;
        _smtc.IsPreviousEnabled = true;
        _smtc.IsEnabled = false;
        _smtc.DisplayUpdater.Type = MediaPlaybackType.Music;
        _smtc.DisplayUpdater.MusicProperties.Title = "手机音频";
        _smtc.DisplayUpdater.MusicProperties.Artist = "WaveBridge";
        _smtc.DisplayUpdater.Update();
        _smtc.ButtonPressed += OnSmtcButtonPressed;

        _deviceWatcher.DevicesChanged += () =>
        {
            DevicesChanged?.Invoke();
            ScheduleRouteRebuild(force: false);
        };

        _listener = new TcpListener(IPAddress.Any, ListenPort);
    }

    public float Volume
    {
        get => _volume;
        set => _volume = Math.Clamp(value, 0f, 1.0f);
    }

    public bool Muted
    {
        get => _muted;
        set
        {
            if (_muted == value) return;
            _muted = value;
            NotifyConfigToPeer();
        }
    }

    public void ToggleMuteFromExternal()
    {
        bool next = !_muted;
        _muted = next;
        _settings.Muted = next;
        _settings.Save();
        NotifyConfigToPeer();
        RaiseStateChanged();
    }

    public LatencyPreset LatencyMode
    {
        get => (LatencyPreset)_latencyPreset;
        set
        {
            int next = (int)value;
            if (_latencyPreset == next) return;
            _latencyPreset = next;
            lock (_audioLock)
            {
                if (_buffer != null) RecreateOutputUnsafe();
            }
            NotifyConfigToPeer();
        }
    }

    public void NotifyConfigToPeer()
    {
        Session? s = CurrentSession;
        if (s == null || s.Cts.IsCancellationRequested) return;
        Task.Run(() => SendConfig(s));
    }

    /// <summary>Selected render endpoint id; null follows the system default output.</summary>
    public string? DeviceId => _deviceId;

    public void Start()
    {
        if (_acceptTask != null) return;
        _acceptTask = Task.Run(AcceptLoopAsync);
    }

    public void SetDevice(string? deviceId)
    {
        deviceId = string.IsNullOrWhiteSpace(deviceId) ? null : deviceId;
        if (_deviceId == deviceId) return;
        _deviceId = deviceId;
        ScheduleRouteRebuild(force: true);
    }

    /// <summary>Switches the transfer mode; applied to the live session and mirrored to the phone.</summary>
    public void SetMode(TransferMode mode)
    {
        Session? s = CurrentSession;
        if (s == null)
        {
            if (_settings.Mode != mode)
            {
                _settings.Mode = mode;
                _settings.Save();
            }
            RaiseStateChanged();
            return;
        }
        if ((TransferMode)s.Mode == mode) return;
        Task.Run(() => ApplyMode(s, mode));
    }

    public void SendCommand(PlaybackCommand cmd)
    {
        Session? s = CurrentSession;
        if (s == null || (TransferMode)s.Mode == TransferMode.PcToPhone) return;
        Task.Run(() => SendControlFrame(s, FrameMedia, [(byte)cmd]));
    }

    public void TogglePlayPause()
    {
        Session? s = CurrentSession;
        if (s == null || (TransferMode)s.Mode == TransferMode.PcToPhone) return;

        SendCommand(PlaybackCommand.PlayPause);
        bool target = !_isPlaying;
        _manualToggleTarget = target;
        Interlocked.Exchange(ref _manualToggleTs, Stopwatch.GetTimestamp());
        _isPlaying = target;
        if (_smtc.IsEnabled)
        {
            _smtc.PlaybackStatus = target ? MediaPlaybackStatus.Playing : MediaPlaybackStatus.Paused;
        }
        RaiseStateChanged();
    }

    public void DisconnectClient() => CurrentSession?.Cancel();

    public AudioTelemetry GetTelemetry()
    {
        int bufferMs = 0;
        lock (_audioLock)
        {
            if (_buffer != null)
            {
                bufferMs = (int)Math.Round(_buffer.BufferedDuration.TotalMilliseconds);
            }
        }

        Session? s = CurrentSession;
        bool connected = _isConnected && s != null;
        var mode = connected ? (TransferMode)s!.Mode : _settings.Mode;
        bool captureReady = connected && s!.PhoneCaptureReady;

        TimeSpan duration = connected && _sessionStartTimestamp > 0
            ? Stopwatch.GetElapsedTime(_sessionStartTimestamp)
            : TimeSpan.Zero;

        return new AudioTelemetry(
            IsListening: _isListening,
            IsConnected: connected,
            Mode: mode,
            PhoneCaptureReady: captureReady,
            EchoIsolated: connected && s!.EchoIsolated,
            IsPlaying: _isPlaying,
            StatusText: BuildStatusText(s, connected, mode, captureReady),
            ClientIp: connected ? s!.RemoteIp : string.Empty,
            PeerName: connected ? s!.PeerName : string.Empty,
            PeerVersion: connected ? s!.PeerVersion : string.Empty,
            CaptureSource: connected ? s!.CaptureName : string.Empty,
            RxSampleRate: _rxSampleRate,
            RxChannels: _rxChannels,
            BufferMs: bufferMs,
            BitrateKbps: connected ? _smoothedBitrateKbps : 0,
            SessionDuration: duration,
            Volume: _volume,
            Muted: _muted,
            LatencyMode: (LatencyPreset)_latencyPreset,
            LastError: _listenError ?? _lastError);
    }

    private string BuildStatusText(Session? s, bool connected, TransferMode mode, bool captureReady)
    {
        if (!_isListening) return _listenError != null ? $"端口 {ListenPort} 监听失败" : "正在启动监听…";
        if (!connected || s == null) return "等待手机连接";
        return mode switch
        {
            TransferMode.PhoneToPc => captureReady ? "手机 → 电脑" : "等待手机授权",
            TransferMode.PcToPhone => "电脑 → 手机",
            _ => !captureReady
                ? "双向 · 等待授权"
                : "双向同步中"
        };
    }

    /// <summary>Combined 0..1 band levels of everything currently flowing (phone audio and PC audio).</summary>
    public void CopySpectrumLevels(Span<float> destination)
    {
        int len = Math.Min(destination.Length, SpectrumAnalyzer.Bands);
        if (!_isConnected)
        {
            destination[..len].Clear();
            return;
        }

        _rxAnalyzer.CopyLevels(destination);
        _txAnalyzer.CopyLevels(_txScratch);
        for (int i = 0; i < len; i++)
        {
            if (_txScratch[i] > destination[i]) destination[i] = _txScratch[i];
        }
    }

    private Session? CurrentSession
    {
        get { lock (_sessionLock) return _session; }
    }

    private void OnSmtcButtonPressed(SystemMediaTransportControls sender, SystemMediaTransportControlsButtonPressedEventArgs e)
    {
        switch (e.Button)
        {
            case SystemMediaTransportControlsButton.Play:
            case SystemMediaTransportControlsButton.Pause:
                TogglePlayPause();
                break;
            case SystemMediaTransportControlsButton.Next:
                SendCommand(PlaybackCommand.Next);
                break;
            case SystemMediaTransportControlsButton.Previous:
                SendCommand(PlaybackCommand.Previous);
                break;
        }
    }

    private async Task AcceptLoopAsync()
    {
        try
        {
            _listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            _listener.Start();
            _isListening = true;
            _listenError = null;
            RaiseStateChanged();

            while (!_shutdownCts.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(_shutdownCts.Token).ConfigureAwait(false);
                _ = Task.Factory.StartNew(() => HandleClient(client), TaskCreationOptions.LongRunning);
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        catch (Exception ex)
        {
            _isListening = false;
            _listenError = ex.Message;
            RaiseStateChanged();
        }
    }

    // =========================================================================
    // Session lifecycle
    // =========================================================================

    private void HandleClient(TcpClient client)
    {
        string remoteIp = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "未知设备";
        Session? session = null;

        try
        {
            client.NoDelay = true;
            client.ReceiveBufferSize = 65536;
            client.SendBufferSize = 65536;
            client.ReceiveTimeout = ReadTimeoutMs;
            client.SendTimeout = 3000;
            var stream = client.GetStream();

            // Handshake: Java UTF magic (2-byte BE length + UTF-8), requested mode, capture-ready flag.
            byte[] hdr = new byte[64];
            stream.ReadExactly(hdr, 0, 2);
            ushort magicLen = BinaryPrimitives.ReadUInt16BigEndian(hdr.AsSpan(0, 2));
            if (magicLen == 0 || magicLen > 32) return;
            stream.ReadExactly(hdr, 0, magicLen);
            if (!string.Equals(Encoding.UTF8.GetString(hdr, 0, magicLen), Magic, StringComparison.Ordinal)) return;
            stream.ReadExactly(hdr, 0, 2);
            var mode = ModeFromWire(hdr[0]) ?? _settings.Mode;

            session = new Session(client, stream, remoteIp, CancellationTokenSource.CreateLinkedTokenSource(_shutdownCts.Token))
            {
                PhoneCaptureReady = hdr[1] != 0,
                Mode = (int)mode
            };

            Session? previous;
            lock (_sessionLock)
            {
                previous = _session;
                _session = session;
            }
            previous?.Cancel();

            _rxAnalyzer.Reset();
            _txAnalyzer.Reset();
            ResetPhonePlaybackTracking();
            _sessionStartTimestamp = Stopwatch.GetTimestamp();
            _bytesSinceRateMark = 0;
            _rateMarkTimestamp = _sessionStartTimestamp;
            _smoothedBitrateKbps = 0;
            _lastError = null;
            _isConnected = true;

            ApplyMode(session, mode);
            SendPeerInfo(session);
            SendConfig(session);
            var s = session;
            _ = Task.Run(() => PingLoopAsync(s));
            ReadLoop(session);
        }
        catch (Exception ex) when (ex is IOException or EndOfStreamException or ObjectDisposedException or SocketException or OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _lastError = ex.Message;
        }
        finally
        {
            if (session != null)
            {
                session.Cancel();
                StopLoopback(session);

                bool wasCurrent;
                lock (_sessionLock)
                {
                    wasCurrent = ReferenceEquals(_session, session);
                    if (wasCurrent) _session = null;
                }

                if (wasCurrent)
                {
                    _isConnected = false;
                    ResetPhonePlaybackTracking();
                    _rxAnalyzer.Reset();
                    _txAnalyzer.Reset();
                    SetSmtcActive(false);
                    StopPlayback();
                    RaiseStateChanged();
                }
                session.Cts.Dispose();
            }

            try { client.Close(); } catch { }
        }
    }

    private void ReadLoop(Session s)
    {
        byte[] hdr = new byte[5];
        byte[] buf = new byte[16384];
        byte[] drain = new byte[8192];

        while (!s.Cts.IsCancellationRequested)
        {
            s.Stream.ReadExactly(hdr, 0, 5);
            byte type = hdr[0];
            int len = BinaryPrimitives.ReadInt32BigEndian(hdr.AsSpan(1, 4));
            if (len < 0 || len > MaxFrameBytes) return;
            if (len > buf.Length) buf = new byte[Math.Min(MaxFrameBytes, Math.Max(len, buf.Length * 2))];
            if (len > 0) s.Stream.ReadExactly(buf, 0, len);

            switch (type)
            {
                case FrameAudio:
                    HandlePhoneAudio(s, buf, len, drain);
                    break;
                case FrameMode:
                    if (len >= 1 && ModeFromWire(buf[0]) is { } mode) ApplyMode(s, mode);
                    break;
                case FrameCapture:
                    if (len >= 1)
                    {
                        s.PhoneCaptureReady = buf[0] != 0;
                        RaiseStateChanged();
                    }
                    break;
                case FramePeerInfo:
                    if (len > 0)
                    {
                        string raw = Encoding.UTF8.GetString(buf, 0, len).Trim();
                        string[] parts = raw.Split('|', 2);
                        s.PeerName = parts[0].Trim();
                        s.PeerVersion = parts.Length > 1 ? parts[1].Trim() : string.Empty;
                        RaiseStateChanged();
                    }
                    break;
                case FrameConfig:
                    if (len >= 3)
                    {
                        ApplyRemoteConfig(s, buf[0], buf[1], buf[2]);
                    }
                    break;
                case FramePlaybackState:
                    if (len >= 1)
                    {
                        _peerPlaybackHint = buf[0] <= 1 ? buf[0] : -1;
                        EvaluatePhonePlaybackState(s);
                    }
                    break;
            }
        }
    }

    private async Task PingLoopAsync(Session s)
    {
        byte[] ping = [FramePing, 0, 0, 0, 0];
        try
        {
            while (!s.Cts.IsCancellationRequested)
            {
                await Task.Delay(250, s.Cts.Token).ConfigureAwait(false);
                if (Stopwatch.GetElapsedTime(Interlocked.Read(ref s.LastSendTs)).TotalMilliseconds >= PingIntervalMs)
                {
                    SendRaw(s, ping, ping.Length);
                }
                EvaluatePhonePlaybackState(s);
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
    }

    private void ApplyMode(Session s, TransferMode mode)
    {
        lock (s.ModeLock)
        {
            if (s.Cts.IsCancellationRequested) return;
            s.Mode = (int)mode;

            if (_settings.Mode != mode)
            {
                _settings.Mode = mode;
                _settings.Save();
            }

            bool phoneAudioPlays = mode != TransferMode.PcToPhone;
            if (!phoneAudioPlays)
            {
                StopPlayback();
                _rxAnalyzer.Reset();
                ResetPhonePlaybackTracking();
            }
            else if (mode == TransferMode.Bidirectional)
            {
                // In duplex mode Android's AudioManager.isMusicActive() includes RxPlayer,
                // so rely on the excludeUid-captured PCM stream energy instead.
                _peerPlaybackHint = -1;
            }
            if (mode == TransferMode.PhoneToPc) _txAnalyzer.Reset();

            StartLoopback(s);

            SetSmtcActive(phoneAudioPlays);
            SendState(s);
        }
        RaiseStateChanged();
    }

    private void SendState(Session s)
    {
        byte[] name = Encoding.UTF8.GetBytes(s.CaptureName ?? string.Empty);
        byte[] payload = new byte[2 + name.Length];
        payload[0] = ModeToWire((TransferMode)s.Mode);
        payload[1] = (byte)(s.EchoIsolated ? 1 : 0);
        name.CopyTo(payload, 2);
        SendControlFrame(s, FrameState, payload);
    }

    private void SendPeerInfo(Session s)
    {
        string info = $"{AppInfo.MachineDisplayName.Replace('|', ' ')}|{AppInfo.Version}";
        SendControlFrame(s, FramePeerInfo, Encoding.UTF8.GetBytes(info));
    }

    private void SendConfig(Session s)
    {
        byte lat = (byte)Math.Clamp(_latencyPreset, 0, 2);
        byte vol = (byte)Math.Clamp((int)MathF.Round(_volume * 100f), 0, 100);
        byte muted = (byte)(_muted ? 1 : 0);
        SendControlFrame(s, FrameConfig, [lat, vol, muted]);
    }

    private void ApplyRemoteConfig(Session s, byte latencyByte, byte volumePctByte, byte mutedByte)
    {
        bool changed = false;

        if (latencyByte <= 2 && latencyByte != _latencyPreset)
        {
            _latencyPreset = latencyByte;
            _settings.LatencyMode = (LatencyPreset)latencyByte;
            lock (_audioLock)
            {
                if (_buffer != null) RecreateOutputUnsafe();
            }
            changed = true;
        }

        if (volumePctByte <= 100)
        {
            float vol = volumePctByte / 100f;
            if (MathF.Abs(vol - _volume) >= 0.005f)
            {
                _volume = vol;
                _settings.Volume = vol;
                changed = true;
            }
        }

        if (mutedByte <= 1)
        {
            bool muted = mutedByte != 0;
            if (muted != _muted)
            {
                _muted = muted;
                _settings.Muted = muted;
                changed = true;
            }
        }

        if (changed)
        {
            _settings.Save();
            RaiseStateChanged();
        }
        SendConfig(s);
    }

    private void SendControlFrame(Session s, byte type, ReadOnlySpan<byte> payload)
    {
        byte[] frame = new byte[5 + payload.Length];
        frame[0] = type;
        BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(1, 4), payload.Length);
        payload.CopyTo(frame.AsSpan(5));
        SendRaw(s, frame, frame.Length);
    }

    private void SendRaw(Session s, byte[] buf, int count)
    {
        lock (s.WriteLock)
        {
            if (s.Cts.IsCancellationRequested) return;
            try
            {
                s.Stream.Write(buf, 0, count);
                Interlocked.Exchange(ref s.LastSendTs, Stopwatch.GetTimestamp());
            }
            catch
            {
                s.Cancel();
            }
        }
    }

    private static TransferMode? ModeFromWire(byte b) => b switch
    {
        1 => TransferMode.PhoneToPc,
        2 => TransferMode.PcToPhone,
        3 => TransferMode.Bidirectional,
        _ => null
    };

    private static byte ModeToWire(TransferMode mode) => mode switch
    {
        TransferMode.PcToPhone => 2,
        TransferMode.Bidirectional => 3,
        _ => 1
    };

    // =========================================================================
    // Phone -> PC audio
    // =========================================================================

    private void HandlePhoneAudio(Session s, byte[] buf, int len, byte[] drain)
    {
        if (len < 5) return;
        int rate = BinaryPrimitives.ReadInt32BigEndian(buf.AsSpan(0, 4));
        int channels = buf[4];
        if (rate is < 8000 or > 192000 || channels is < 1 or > 2) return;

        UpdateBitrate(len + 5);
        if ((TransferMode)s.Mode == TransferMode.PcToPhone) return;

        int pcmLen = (len - 5) & ~1;
        if (pcmLen <= 0) return;
        var pcm = buf.AsSpan(5, pcmLen);

        _rxSampleRate = rate;
        _rxChannels = channels;
        ReadOnlySpan<short> rawSamples = MemoryMarshal.Cast<byte, short>(pcm);
        _rxAnalyzer.Push(rawSamples, channels, rate);
        UpdatePhoneAudioActivity(s, rawSamples);
        ApplyVolumeInPlace(pcm);
        EnsurePlayback(rate, channels);
        PushSamplesWithLatencyGuard(buf, 5, pcmLen, channels * 2, drain);
    }

    private void ResetPhonePlaybackTracking()
    {
        _isPlaying = false;
        _peerPlaybackHint = -1;
        Interlocked.Exchange(ref _lastPhoneSignalTs, 0);
        Interlocked.Exchange(ref _consecutiveActiveFrames, 0);
        Interlocked.Exchange(ref _manualToggleTs, 0);
    }

    private void UpdatePhoneAudioActivity(Session s, ReadOnlySpan<short> samples)
    {
        // Incoming PCM is captured on Android via AudioPlaybackCapture with excludeUid(self)
        // and inspected before local volume/mute scaling, so digital silence (peak < 24 ≈ -63 dBFS)
        // reliably reflects paused playback even when PC playback is muted.
        bool hasSignal = false;
        for (int i = 0; i < samples.Length; i++)
        {
            int v = samples[i];
            if (v >= 24 || v <= -24)
            {
                hasSignal = true;
                break;
            }
        }

        if (hasSignal)
        {
            Interlocked.Exchange(ref _lastPhoneSignalTs, Stopwatch.GetTimestamp());
            int streak = Interlocked.Increment(ref _consecutiveActiveFrames);
            if (streak >= 2)
            {
                EvaluatePhonePlaybackState(s);
            }
        }
        else
        {
            Interlocked.Exchange(ref _consecutiveActiveFrames, 0);
            EvaluatePhonePlaybackState(s);
        }
    }

    private void EvaluatePhonePlaybackState(Session s)
    {
        if (s.Cts.IsCancellationRequested || (TransferMode)s.Mode == TransferMode.PcToPhone)
        {
            if (_isPlaying)
            {
                _isPlaying = false;
                UpdateSmtcPlaybackStatus();
                RaiseStateChanged();
            }
            return;
        }

        long now = Stopwatch.GetTimestamp();
        long lastSig = Interlocked.Read(ref _lastPhoneSignalTs);
        double silenceMs = lastSig > 0 ? Stopwatch.GetElapsedTime(lastSig, now).TotalMilliseconds : 1e9;
        bool activelyStreamingAudio = Volatile.Read(ref _consecutiveActiveFrames) >= 2 && silenceMs < 300;
        int peerHint = (TransferMode)s.Mode == TransferMode.PhoneToPc ? _peerPlaybackHint : -1;

        bool detectedPlaying;
        if (activelyStreamingAudio)
        {
            detectedPlaying = true;
        }
        else if (peerHint == 0)
        {
            // Android explicitly reports !isMusicActive() and no active PCM signal.
            detectedPlaying = false;
        }
        else if (peerHint == 1)
        {
            // Android reports isMusicActive(): tolerate up to 3.5 s of silence for spoken-word /
            // audiobook pauses without flickering the Play/Pause button.
            detectedPlaying = silenceMs < 3500;
        }
        else
        {
            // Legacy client or Bidirectional mode: rely on captured PCM energy with 1.5 s hold.
            detectedPlaying = silenceMs < 1500;
        }

        long toggleTs = Interlocked.Read(ref _manualToggleTs);
        if (toggleTs != 0)
        {
            double sinceToggleMs = Stopwatch.GetElapsedTime(toggleTs, now).TotalMilliseconds;
            bool target = _manualToggleTarget;
            if (detectedPlaying == target)
            {
                Interlocked.CompareExchange(ref _manualToggleTs, 0, toggleTs);
            }
            else if (sinceToggleMs < 1300)
            {
                // Keep optimistic UI state briefly while phone media player reacts & buffer drains/fills.
                return;
            }
            else
            {
                Interlocked.CompareExchange(ref _manualToggleTs, 0, toggleTs);
            }
        }

        if (_isPlaying != detectedPlaying)
        {
            _isPlaying = detectedPlaying;
            UpdateSmtcPlaybackStatus();
            RaiseStateChanged();
        }
    }

    private void UpdateSmtcPlaybackStatus()
    {
        try
        {
            if (_smtc.IsEnabled)
            {
                _smtc.PlaybackStatus = _isPlaying ? MediaPlaybackStatus.Playing : MediaPlaybackStatus.Paused;
            }
        }
        catch { }
    }

    private void ApplyVolumeInPlace(Span<byte> frameBytes)
    {
        Span<short> samples = MemoryMarshal.Cast<byte, short>(frameBytes);
        float gain = _volume;
        if (_muted || gain <= 0.0005f)
        {
            samples.Clear();
            return;
        }
        if (Math.Abs(gain - 1.0f) <= 0.002f) return;

        for (int i = 0; i < samples.Length; i++)
        {
            int v = (int)MathF.Round(samples[i] * gain);
            samples[i] = (short)Math.Clamp(v, short.MinValue, short.MaxValue);
        }
    }

    private void PushSamplesWithLatencyGuard(byte[] buf, int offset, int count, int frameAlign, byte[] drainBuf)
    {
        var (maxBufferMs, targetTrimMs, _) = GetLatencyThresholds();

        lock (_audioLock)
        {
            if (_buffer == null) return;

            double currentMs = _buffer.BufferedDuration.TotalMilliseconds;
            if (currentMs > maxBufferMs)
            {
                double excessMs = currentMs - targetTrimMs;
                int bytesToDrop = (int)(_buffer.WaveFormat.AverageBytesPerSecond * (excessMs / 1000.0));
                bytesToDrop = (bytesToDrop / frameAlign) * frameAlign;
                while (bytesToDrop > 0)
                {
                    int chunk = Math.Min(bytesToDrop, drainBuf.Length - (drainBuf.Length % frameAlign));
                    int read = _buffer.Read(drainBuf, 0, chunk);
                    if (read <= 0) break;
                    bytesToDrop -= read;
                }
            }

            _buffer.AddSamples(buf, offset, count);
        }
    }

    private (int MaxBufferMs, int TargetTrimMs, int OutputLatencyMs) GetLatencyThresholds()
    {
        return (LatencyPreset)_latencyPreset switch
        {
            LatencyPreset.Low => (220, 90, 40),
            LatencyPreset.Stable => (1200, 450, 120),
            _ => (440, 180, 70)
        };
    }

    private void EnsurePlayback(int sampleRate, int channels)
    {
        lock (_audioLock)
        {
            var fmt = _buffer?.WaveFormat;
            if (fmt != null && fmt.SampleRate == sampleRate && fmt.Channels == channels) return;

            DisposeOutputUnsafe();
            _buffer = new BufferedWaveProvider(new WaveFormat(sampleRate, 16, channels))
            {
                BufferDuration = TimeSpan.FromSeconds(4),
                DiscardOnBufferOverflow = true
            };
            RecreateOutputUnsafe();
        }
    }

    private void RecreateOutputUnsafe()
    {
        DisposeOutputUnsafe();
        if (_buffer == null) return;

        var device = AudioDeviceWatcher.OpenRenderDevice(_deviceId);
        if (device == null)
        {
            _lastError = "未找到可用的播放设备";
            return;
        }

        try
        {
            var output = new WasapiOut(device, AudioClientShareMode.Shared, true, GetLatencyThresholds().OutputLatencyMs);
            output.PlaybackStopped += (_, e) =>
            {
                if (e.Exception != null) ScheduleRouteRebuild(force: true);
            };
            output.Init(_buffer);
            output.Play();
            _output = output;
            _outputDevice = device;
        }
        catch (Exception ex)
        {
            device.Dispose();
            _lastError = $"播放设备打开失败：{ex.Message}";
        }
    }

    private void DisposeOutputUnsafe()
    {
        try { _output?.Stop(); } catch { }
        try { _output?.Dispose(); } catch { }
        try { _outputDevice?.Dispose(); } catch { }
        _output = null;
        _outputDevice = null;
    }

    private void StopPlayback()
    {
        lock (_audioLock)
        {
            DisposeOutputUnsafe();
            _buffer = null;
        }
    }

    // =========================================================================
    // PC -> Phone audio (loopback of the selected sound card)
    // =========================================================================

    private void StartLoopback(Session s)
    {
        lock (s.LoopbackLock)
        {
            StopLoopbackUnsafe(s);
            var mode = (TransferMode)s.Mode;
            if (s.Cts.IsCancellationRequested || mode == TransferMode.PhoneToPc)
            {
                s.CaptureName = string.Empty;
                return;
            }

            ILoopbackSource? source = null;
            bool isolated = false;
            string? isolationError = null;

            // In duplex the phone's audio is played on this PC; a plain device loopback would send it
            // straight back to the phone (echo). Prefer process loopback that excludes our own process.
            if (mode == TransferMode.Bidirectional)
            {
                source = ProcessLoopbackSource.TryCreateExcludingCurrentProcess("系统全部声音（已排除 WaveBridge）", out isolationError);
                isolated = source != null;
            }

            string? deviceId = null;
            if (source == null)
            {
                var device = AudioDeviceWatcher.OpenRenderDevice(_deviceId);
                if (device == null)
                {
                    s.CaptureName = "未找到可用的声卡";
                    return;
                }
                deviceId = device.ID;
                try
                {
                    source = new DeviceLoopbackSource(device);
                }
                catch (Exception ex)
                {
                    device.Dispose();
                    s.CaptureName = "声卡捕获失败";
                    _lastError = ex.Message;
                    return;
                }
            }

            s.EchoIsolated = isolated;
            s.CaptureName = source.DisplayName;
            s.LoopbackDeviceId = deviceId;
            if (mode == TransferMode.Bidirectional && !isolated) _lastError = $"回声隔离不可用：{isolationError}";

            var fmt = source.WaveFormat;
            var (outRate, decimation) = GetSenderFormat(fmt);
            byte[][] packet = [new byte[10 + 32768]];
            var src = source;

            src.DataAvailable += (buffer, count) =>
            {
                if (!ReferenceEquals(s.Loopback, src) || s.Cts.IsCancellationRequested || count <= 0) return;
                int pcmBytes = ConvertLoopbackToPcm16Stereo(buffer.AsSpan(0, count), fmt, decimation, ref packet[0]);
                if (pcmBytes <= 0) return;

                byte[] p = packet[0];
                _txAnalyzer.Push(MemoryMarshal.Cast<byte, short>(p.AsSpan(10, pcmBytes)), 2, outRate);
                p[0] = FrameAudio;
                BinaryPrimitives.WriteInt32BigEndian(p.AsSpan(1, 4), 5 + pcmBytes);
                BinaryPrimitives.WriteInt32BigEndian(p.AsSpan(5, 4), outRate);
                p[9] = 2;
                SendRaw(s, p, 10 + pcmBytes);
                UpdateBitrate(10 + pcmBytes);
            };
            src.Stopped += ex =>
            {
                if (ex != null && ReferenceEquals(s.Loopback, src) && !s.Cts.IsCancellationRequested)
                {
                    _lastError = ex.Message;
                    ScheduleRouteRebuild(force: true);
                }
            };

            s.Loopback = src;
            try
            {
                src.Start();
            }
            catch (Exception ex)
            {
                _lastError = ex.Message;
                s.CaptureName = "声卡捕获失败";
                StopLoopbackUnsafe(s);
            }
        }
    }

    private static void StopLoopbackUnsafe(Session s)
    {
        var src = s.Loopback;
        s.Loopback = null;
        s.LoopbackDeviceId = null;
        try { src?.Dispose(); } catch { }
    }

    private static void StopLoopback(Session s)
    {
        lock (s.LoopbackLock) StopLoopbackUnsafe(s);
    }

    /// <summary>
    /// Re-opens capture and playback after the selected device changed, the system default output
    /// changed (when following the default) or a device failed. Debounced: device notifications
    /// arrive in bursts.
    /// </summary>
    private void ScheduleRouteRebuild(bool force)
    {
        if (_disposed) return;
        if (force) Interlocked.Exchange(ref _rebuildScheduled, 2);
        else if (Interlocked.CompareExchange(ref _rebuildScheduled, 1, 0) != 0) return;

        Task.Run(async () =>
        {
            await Task.Delay(400).ConfigureAwait(false);
            bool forced = Interlocked.Exchange(ref _rebuildScheduled, 0) == 2;
            if (_disposed) return;

            string? effectiveId = AudioDeviceWatcher.ResolveRenderDeviceId(_deviceId);

            lock (_audioLock)
            {
                if (_buffer != null && (forced || _output == null || _outputDevice?.ID != effectiveId))
                {
                    RecreateOutputUnsafe();
                }
            }

            Session? s = CurrentSession;
            if (s != null && !s.Cts.IsCancellationRequested)
            {
                var mode = (TransferMode)s.Mode;
                bool deviceLoopback = s.Loopback is DeviceLoopbackSource;
                bool needsRestart = mode != TransferMode.PhoneToPc &&
                    (forced || s.Loopback == null || (deviceLoopback && s.LoopbackDeviceId != effectiveId));
                if (needsRestart)
                {
                    lock (s.ModeLock)
                    {
                        StartLoopback(s);
                        SendState(s);
                    }
                }
            }
            RaiseStateChanged();
        });
    }

    /// <summary>
    /// Output format sent to the phone. High device rates (88.2/96/176.4/192 kHz) are decimated
    /// to 44.1/48 kHz to keep Wi-Fi bandwidth and phone-side resampling sane.
    /// </summary>
    private static (int SampleRate, int Decimation) GetSenderFormat(WaveFormat fmt)
    {
        int rate = fmt.SampleRate;
        int decimation = 1;
        if (rate > 48000)
        {
            if (rate % 48000 == 0) decimation = rate / 48000;
            else if (rate % 44100 == 0) decimation = rate / 44100;
        }
        return (rate / decimation, decimation);
    }

    /// <summary>
    /// Converts WASAPI loopback IEEE Float32 (or PCM16) audio into signed 16-bit stereo PCM
    /// directly inside packetBuf[10..], optionally decimating high sample rates.
    /// The outgoing stream is sent at unity gain: the PC volume / mute controls only affect
    /// local playback of phone audio, they must not change what the phone receives.
    /// </summary>
    private static int ConvertLoopbackToPcm16Stereo(ReadOnlySpan<byte> src, WaveFormat fmt, int decimation, ref byte[] packetBuf)
    {
        const int offset = 10;
        int srcCh = Math.Max(1, fmt.Channels);
        bool isFloat = fmt.Encoding == WaveFormatEncoding.IeeeFloat ||
                       (fmt.Encoding == WaveFormatEncoding.Extensible && fmt.BitsPerSample == 32);

        int bytesPerSample = fmt.BitsPerSample / 8;
        if (bytesPerSample <= 0) return 0;
        if (!isFloat && fmt.BitsPerSample != 16) return 0;

        int dec = Math.Max(1, decimation);
        int srcFrames = src.Length / (bytesPerSample * srcCh);
        int frames = srcFrames / dec;
        if (frames <= 0) return 0;

        int pcmBytes = frames * 2 * 2; // stereo 16-bit
        if (offset + pcmBytes > packetBuf.Length)
        {
            packetBuf = new byte[offset + Math.Max(pcmBytes, packetBuf.Length * 2)];
        }

        Span<short> dst = MemoryMarshal.Cast<byte, short>(packetBuf.AsSpan(offset, pcmBytes));
        float inv = 1f / dec;

        if (isFloat)
        {
            ReadOnlySpan<float> fSrc = MemoryMarshal.Cast<byte, float>(src[..(srcFrames * srcCh * 4)]);
            for (int f = 0; f < frames; f++)
            {
                float l = 0f, r = 0f;
                int baseFrame = f * dec;
                for (int k = 0; k < dec; k++)
                {
                    int idx = (baseFrame + k) * srcCh;
                    l += fSrc[idx];
                    r += srcCh >= 2 ? fSrc[idx + 1] : fSrc[idx];
                }
                l = Math.Clamp(l * inv, -1f, 1f);
                r = Math.Clamp(r * inv, -1f, 1f);
                dst[f * 2] = (short)(l * 32767f);
                dst[f * 2 + 1] = (short)(r * 32767f);
            }
        }
        else
        {
            ReadOnlySpan<short> sSrc = MemoryMarshal.Cast<byte, short>(src[..(srcFrames * srcCh * 2)]);
            for (int f = 0; f < frames; f++)
            {
                int l = 0, r = 0;
                int baseFrame = f * dec;
                for (int k = 0; k < dec; k++)
                {
                    int idx = (baseFrame + k) * srcCh;
                    l += sSrc[idx];
                    r += srcCh >= 2 ? sSrc[idx + 1] : sSrc[idx];
                }
                dst[f * 2] = (short)Math.Clamp(l / dec, short.MinValue, short.MaxValue);
                dst[f * 2 + 1] = (short)Math.Clamp(r / dec, short.MinValue, short.MaxValue);
            }
        }

        return pcmBytes;
    }

    private void UpdateBitrate(int bytes)
    {
        Interlocked.Add(ref _bytesSinceRateMark, bytes);
        long now = Stopwatch.GetTimestamp();
        double elapsedSec = Stopwatch.GetElapsedTime(Interlocked.Read(ref _rateMarkTimestamp), now).TotalSeconds;
        if (elapsedSec >= 0.5)
        {
            long total = Interlocked.Exchange(ref _bytesSinceRateMark, 0);
            Interlocked.Exchange(ref _rateMarkTimestamp, now);
            double instantKbps = (total * 8.0) / (elapsedSec * 1000.0);
            _smoothedBitrateKbps = _smoothedBitrateKbps <= 1.0
                ? instantKbps
                : (_smoothedBitrateKbps * 0.7 + instantKbps * 0.3);
        }
    }

    private void SetSmtcActive(bool active)
    {
        try
        {
            _smtc.IsEnabled = active;
            _smtc.PlaybackStatus = !active
                ? MediaPlaybackStatus.Closed
                : (_isPlaying ? MediaPlaybackStatus.Playing : MediaPlaybackStatus.Paused);
        }
        catch { }
    }

    private void RaiseStateChanged() => StateChanged?.Invoke();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _shutdownCts.Cancel(); } catch { }
        DisconnectClient();
        try { _listener.Stop(); } catch { }
        StopPlayback();
        SetSmtcActive(false);
        _deviceWatcher.Dispose();
        try { _smtcPlayer.Dispose(); } catch { }
        _shutdownCts.Dispose();
    }
}
