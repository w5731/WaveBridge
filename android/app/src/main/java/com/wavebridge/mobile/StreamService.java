package com.wavebridge.mobile;

import android.Manifest;
import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.app.Service;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.content.pm.ServiceInfo;
import android.media.AudioAttributes;
import android.media.AudioFormat;
import android.media.AudioManager;
import android.media.AudioPlaybackCaptureConfiguration;
import android.media.AudioRecord;
import android.media.AudioTrack;
import android.media.projection.MediaProjection;
import android.media.projection.MediaProjectionManager;
import android.net.wifi.WifiManager;
import android.os.Build;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;
import android.os.PowerManager;
import android.os.Process;
import android.os.SystemClock;
import android.util.Log;
import android.view.KeyEvent;

import java.io.EOFException;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.InetSocketAddress;
import java.net.Socket;
import java.nio.charset.StandardCharsets;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.RejectedExecutionException;

/**
 * One persistent connection to the PC (protocol v3, see PROTOCOL.md). The transfer mode can be switched
 * from either side while connected; the PC confirms every change with a STATE frame and this service
 * follows it, so the phone always shows the same mode as the PC.
 */
public class StreamService extends Service {
    public static final int PORT = 38651;
    public static final String ACTION_START = "com.wavebridge.mobile.ACTION_START";
    public static final String ACTION_STOP = "com.wavebridge.mobile.ACTION_STOP";
    public static final String ACTION_SET_MODE = "com.wavebridge.mobile.ACTION_SET_MODE";
    public static final String ACTION_SET_CONFIG = "com.wavebridge.mobile.ACTION_SET_CONFIG";
    public static final String ACTION_PROJECTION = "com.wavebridge.mobile.ACTION_PROJECTION";
    public static final String MODE_PHONE_TO_PC = "phone_to_pc";
    public static final String MODE_PC_TO_PHONE = "pc_to_phone";
    public static final String MODE_BIDIRECTIONAL = "bidirectional";

    public static final int LATENCY_LOW = 0;
    public static final int LATENCY_BALANCED = 1;
    public static final int LATENCY_STABLE = 2;

    private static final String MAGIC = "WAVEBRIDGE/3";
    private static final byte FRAME_AUDIO = 1;
    private static final byte FRAME_MODE = 2;
    private static final byte FRAME_STATE = 3;
    private static final byte FRAME_MEDIA = 4;
    private static final byte FRAME_CAPTURE = 5;
    private static final byte FRAME_PING = 6;
    private static final byte FRAME_PEER_INFO = 7;
    private static final byte FRAME_CONFIG = 8;
    private static final byte FRAME_PLAYBACK_STATE = 9;

    // 48 kHz * 2 ch * 2 bytes * 20 ms = 3840 bytes
    private static final int SAMPLE_RATE = 48000;
    private static final int CHANNELS = 2;
    private static final int CAPTURE_BYTES = 3840;
    private static final int MAX_FRAME_BYTES = 1024 * 1024;
    private static final int READ_TIMEOUT_MS = 6000;    // PC sends audio or a ping at least every second
    private static final int PING_INTERVAL_MS = 1000;

    // PC -> Phone jitter buffer capacity (fits Low / Balanced / Stable dynamically)
    private static final int RX_TRACK_CAPACITY_MS = 750;
    private static final String CHANNEL_ID = "wavebridge";
    private static final int NOTIFY_ID = 7;

    public enum State {
        IDLE,
        CONNECTING,
        STREAMING,
        RECONNECTING,
        ERROR
    }

    public interface StateListener {
        void onStateChanged(State state, String mode, String host, String message);
    }

    private static volatile State currentState = State.IDLE;
    private static volatile String currentMode = MODE_PHONE_TO_PC;
    private static volatile String currentHost = "";
    private static volatile String currentMessage = "";
    private static volatile String pcCaptureName = "";
    private static volatile String pcDeviceName = "";
    private static volatile String pcAppVersion = "";
    private static volatile boolean pcEchoIsolated;
    private static volatile boolean captureReady;
    private static volatile String captureError = "";
    private static volatile int latencyPreset = LATENCY_BALANCED;
    private static volatile int pcVolumePct = 100;
    private static volatile boolean pcMuted = false;
    private static volatile boolean configSynced = false;
    private static volatile int activeSampleRate = SAMPLE_RATE;
    private static volatile int activeChannels = CHANNELS;
    private static volatile int rxBufferMs = 0;
    private static volatile double smoothedBitrateKbps = 0.0;
    private static volatile long streamStartElapsedMs = 0L;
    private static volatile StateListener uiListener = null;
    private static final SpectrumAnalyzer txAnalyzer = new SpectrumAnalyzer();
    private static final SpectrumAnalyzer rxAnalyzer = new SpectrumAnalyzer();

    private final Object rateLock = new Object();
    private long bytesSinceRateMark = 0L;
    private long rateMarkMs = 0L;
    private volatile RxPlayer activePlayer;

    private final Handler mainHandler = new Handler(Looper.getMainLooper());
    private final ExecutorService controlExecutor = Executors.newSingleThreadExecutor(r -> {
        Thread t = new Thread(r, "WaveBridge-control");
        t.setDaemon(true);
        return t;
    });
    private final Object writeLock = new Object();
    private final Object captureLock = new Object();
    private volatile boolean running;
    private volatile boolean autoReconnect = true;
    private volatile String desiredMode = MODE_PHONE_TO_PC;
    private volatile Socket activeSocket;
    private volatile OutputStream activeOut;
    private volatile long lastSendMs;
    private volatile int lastSentPlaybackState = -1;
    private Thread sessionThread;
    private PowerManager.WakeLock wakeLock;
    private WifiManager.WifiLock wifiLock;

    private MediaProjection projection;
    private MediaProjection.Callback projectionCallback;
    private AudioRecord recorder;
    private Thread captureThread;

    public static State getCurrentState() { return currentState; }
    public static String getCurrentMode() { return currentMode; }
    public static String getCurrentHost() { return currentHost; }
    public static String getCurrentMessage() { return currentMessage; }
    public static String getPcCaptureName() { return pcCaptureName; }
    public static String getPcDeviceName() { return pcDeviceName; }
    public static String getPcAppVersion() { return pcAppVersion; }
    public static boolean isPcEchoIsolated() { return pcEchoIsolated; }
    public static boolean isCaptureReady() { return captureReady; }
    public static String getCaptureError() { return captureError; }
    public static int getLatencyPreset() { return latencyPreset; }
    public static int getPcVolumePct() { return pcVolumePct; }
    public static boolean isPcMuted() { return pcMuted; }
    public static boolean isConfigSynced() { return configSynced; }
    public static int getActiveSampleRate() { return activeSampleRate; }
    public static int getActiveChannels() { return activeChannels; }
    public static int getRxBufferMs() { return rxBufferMs; }
    public static double getBitrateKbps() { return smoothedBitrateKbps; }
    public static long getStreamStartElapsedMs() { return streamStartElapsedMs; }

    public static String getLocalDeviceName() {
        String brand = Build.MANUFACTURER != null ? Build.MANUFACTURER.trim() : "";
        String model = Build.MODEL != null ? Build.MODEL.trim() : "";
        if (model.isEmpty()) return brand.isEmpty() ? "Android 手机" : brand;
        if (!brand.isEmpty() && !model.toLowerCase(java.util.Locale.US).startsWith(brand.toLowerCase(java.util.Locale.US))) {
            String capBrand = brand.substring(0, 1).toUpperCase(java.util.Locale.US) + brand.substring(1);
            return capBrand + " " + model;
        }
        return model;
    }

    public static boolean modeNeedsCapture(String mode) {
        return !MODE_PC_TO_PHONE.equals(mode);
    }

    /** True while connected in a mode that sends phone audio but capture has not been granted yet. */
    public static boolean isCaptureNeeded() {
        return isServiceActive() && modeNeedsCapture(currentMode) && !captureReady;
    }

    /** Merges phone-capture and PC-audio band levels into dst (cleared first). */
    public static void copySpectrum(float[] dst) {
        java.util.Arrays.fill(dst, 0f);
        txAnalyzer.mergeLevelsInto(dst);
        rxAnalyzer.mergeLevelsInto(dst);
    }

    public static boolean isServiceActive() {
        State s = currentState;
        return s == State.CONNECTING || s == State.STREAMING || s == State.RECONNECTING;
    }

    public static void setStateListener(StateListener listener) {
        uiListener = listener;
    }

    @Override
    public void onCreate() {
        super.onCreate();
        createChannel();
    }

    @Override
    public int onStartCommand(Intent intent, int flags, int startId) {
        String action = intent != null ? intent.getAction() : null;
        if (ACTION_STOP.equals(action)) {
            stopStreamingAndSelf();
            return START_NOT_STICKY;
        }
        if (ACTION_SET_MODE.equals(action)) {
            if (running) requestMode(normalizeMode(intent.getStringExtra("mode")));
            return START_NOT_STICKY;
        }
        if (ACTION_SET_CONFIG.equals(action)) {
            if (running) {
                int lat = intent.getIntExtra("latencyPreset", -1);
                int vol = intent.getIntExtra("pcVolumePct", -1);
                int muted = intent.getIntExtra("pcMuted", -1);
                requestConfigUpdate(lat, vol, muted);
            }
            return START_NOT_STICKY;
        }
        if (ACTION_PROJECTION.equals(action)) {
            if (running) attachProjection(intent.getIntExtra("resultCode", 0), intent.getParcelableExtra("projection"));
            return START_NOT_STICKY;
        }
        if (running || intent == null) return START_NOT_STICKY;

        String host = intent.getStringExtra("host");
        if (host == null || host.trim().isEmpty()) {
            stopSelf();
            return START_NOT_STICKY;
        }

        desiredMode = normalizeMode(intent.getStringExtra("mode"));
        autoReconnect = intent.getBooleanExtra("autoReconnect", true);
        int requestedLatency = intent.getIntExtra("latencyPreset", LATENCY_BALANCED);
        latencyPreset = Math.max(LATENCY_LOW, Math.min(LATENCY_STABLE, requestedLatency));
        currentMode = desiredMode;
        currentHost = host.trim();
        pcCaptureName = "";
        pcDeviceName = intent.getStringExtra("pcHintName") != null ? intent.getStringExtra("pcHintName") : "";
        pcAppVersion = "";
        configSynced = false;
        captureReady = false;
        captureError = "";
        activeSampleRate = SAMPLE_RATE;
        activeChannels = CHANNELS;
        rxBufferMs = 0;
        smoothedBitrateKbps = 0.0;
        txAnalyzer.reset();
        rxAnalyzer.reset();

        Intent token = intent.getParcelableExtra("projection");
        startForegroundCompat(token != null, "正在连接 " + currentHost + "…");

        running = true;
        acquireLocks();
        if (token != null) attachProjection(intent.getIntExtra("resultCode", 0), token);

        publishState(State.CONNECTING, "正在连接 " + currentHost + "…");
        final String h = currentHost;
        sessionThread = new Thread(() -> sessionLoop(h), "WaveBridge-session");
        sessionThread.start();
        return START_NOT_STICKY;
    }

    private static String normalizeMode(String mode) {
        if (MODE_PC_TO_PHONE.equals(mode) || MODE_BIDIRECTIONAL.equals(mode)) return mode;
        return MODE_PHONE_TO_PC;
    }

    private void startForegroundCompat(boolean withProjection, String text) {
        Notification n = buildNotification(text);
        int type = ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PLAYBACK;
        if (withProjection) type |= ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION;
        startForeground(NOTIFY_ID, n, type);
    }

    private void acquireLocks() {
        try {
            PowerManager pm = (PowerManager) getSystemService(POWER_SERVICE);
            if (pm != null) {
                wakeLock = pm.newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "WaveBridge:stream");
                wakeLock.setReferenceCounted(false);
                wakeLock.acquire();
            }
        } catch (Exception ignored) {}

        try {
            WifiManager wm = (WifiManager) getApplicationContext().getSystemService(WIFI_SERVICE);
            if (wm != null) {
                wifiLock = wm.createWifiLock(WifiManager.WIFI_MODE_FULL_LOW_LATENCY, "WaveBridge:wifi");
                wifiLock.setReferenceCounted(false);
                wifiLock.acquire();
            }
        } catch (Exception ignored) {}
    }

    private void releaseLocks() {
        try { if (wakeLock != null && wakeLock.isHeld()) wakeLock.release(); } catch (Exception ignored) {}
        try { if (wifiLock != null && wifiLock.isHeld()) wifiLock.release(); } catch (Exception ignored) {}
    }

    // =========================================================================
    // Mode switching
    // =========================================================================

    private void requestMode(String mode) {
        desiredMode = mode;
        if (activeOut != null) {
            sendFrame(FRAME_MODE, new byte[]{modeToWire(mode)}, 0, 1);
        } else {
            currentMode = mode;
            publishState(currentState, currentMessage);
        }
    }

    private void requestConfigUpdate(int lat, int volPct, int mutedFlag) {
        if (lat >= LATENCY_LOW && lat <= LATENCY_STABLE) {
            latencyPreset = lat;
            RxPlayer p = activePlayer;
            if (p != null) p.setLatencyPreset(lat);
        }
        if (volPct >= 0 && volPct <= 100) {
            pcVolumePct = volPct;
        }
        if (mutedFlag == 0 || mutedFlag == 1) {
            pcMuted = mutedFlag == 1;
        }
        byte bLat = (lat >= LATENCY_LOW && lat <= LATENCY_STABLE) ? (byte) lat : (byte) 0xFF;
        byte bVol = (volPct >= 0 && volPct <= 100) ? (byte) volPct : (byte) 0xFF;
        byte bMuted = (mutedFlag == 0 || mutedFlag == 1) ? (byte) mutedFlag : (byte) 0xFF;
        if (activeOut != null) {
            sendFrame(FRAME_CONFIG, new byte[]{bLat, bVol, bMuted}, 0, 3);
        }
        publishState(currentState, currentMessage);
    }

    private String resolveAppVersion() {
        try {
            String v = getPackageManager().getPackageInfo(getPackageName(), 0).versionName;
            if (v != null && !v.isEmpty()) return v;
        } catch (Exception ignored) {}
        return "1.0.0";
    }

    private void sendPeerInfo() {
        if (activeOut == null) return;
        String safeName = getLocalDeviceName().replace('|', ' ').trim();
        byte[] payload = (safeName + "|" + resolveAppVersion()).getBytes(StandardCharsets.UTF_8);
        sendFrame(FRAME_PEER_INFO, payload, 0, payload.length);
    }

    private void updateBitrate(int bytes) {
        synchronized (rateLock) {
            bytesSinceRateMark += bytes;
            long now = SystemClock.elapsedRealtime();
            if (rateMarkMs == 0L) {
                rateMarkMs = now;
                return;
            }
            long elapsedMs = now - rateMarkMs;
            if (elapsedMs >= 500L) {
                double instantKbps = (bytesSinceRateMark * 8.0) / elapsedMs;
                bytesSinceRateMark = 0L;
                rateMarkMs = now;
                smoothedBitrateKbps = smoothedBitrateKbps <= 1.0
                        ? instantKbps
                        : (smoothedBitrateKbps * 0.7 + instantKbps * 0.3);
            }
        }
    }

    private static byte modeToWire(String mode) {
        if (MODE_PC_TO_PHONE.equals(mode)) return 2;
        if (MODE_BIDIRECTIONAL.equals(mode)) return 3;
        return 1;
    }

    private static String modeFromWire(int b) {
        if (b == 2) return MODE_PC_TO_PHONE;
        if (b == 3) return MODE_BIDIRECTIONAL;
        return MODE_PHONE_TO_PC;
    }

    // =========================================================================
    // Phone audio capture (MediaProjection, kept for the whole service lifetime)
    // =========================================================================

    private void attachProjection(int resultCode, Intent token) {
        if (token == null) return;
        synchronized (captureLock) {
            if (recorder != null) return;
            try {
                // AudioPlaybackCapture is routed through AudioRecord, which strictly requires RECORD_AUDIO on Android 10+.
                if (checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) {
                    throw new SecurityException("缺少录音权限（仅用于内录，不会开启麦克风）");
                }

                // Android 14+: the mediaProjection FGS type must be active before getMediaProjection().
                startForegroundCompat(true, currentMessage.isEmpty() ? "WaveBridge" : currentMessage);

                MediaProjectionManager mm = (MediaProjectionManager) getSystemService(MEDIA_PROJECTION_SERVICE);
                if (mm == null) throw new IllegalStateException("系统不支持媒体投影");
                MediaProjection mp = mm.getMediaProjection(resultCode, token);
                if (mp == null) throw new IllegalStateException("未获取媒体音频捕获授权");

                MediaProjection.Callback cb = new MediaProjection.Callback() {
                    @Override
                    public void onStop() {
                        releaseCapture();
                        sendCaptureFlag();
                        publishState(currentState, currentMessage);
                    }
                };
                mp.registerCallback(cb, mainHandler);

                // Our own UID is always excluded so PC audio we play is never captured and echoed back.
                AudioPlaybackCaptureConfiguration cfg = new AudioPlaybackCaptureConfiguration.Builder(mp)
                        .addMatchingUsage(AudioAttributes.USAGE_MEDIA)
                        .addMatchingUsage(AudioAttributes.USAGE_GAME)
                        .addMatchingUsage(AudioAttributes.USAGE_UNKNOWN)
                        .excludeUid(Process.myUid())
                        .build();

                int chosenRate = SAMPLE_RATE;
                AudioRecord rec = createCaptureRecord(cfg, SAMPLE_RATE);
                if (rec == null) {
                    chosenRate = 44100;
                    rec = createCaptureRecord(cfg, chosenRate);
                }
                if (rec == null) {
                    mp.unregisterCallback(cb);
                    mp.stop();
                    throw new IllegalStateException("音频捕获初始化失败，请确认设备支持内录");
                }

                final int captureRate = chosenRate;
                final AudioRecord activeRec = rec;
                projection = mp;
                projectionCallback = cb;
                recorder = activeRec;
                activeRec.startRecording();
                captureReady = true;
                captureError = "";
                activeSampleRate = captureRate;
                captureThread = new Thread(() -> captureLoop(activeRec, captureRate), "WaveBridge-capture");
                captureThread.start();
            } catch (Exception e) {
                Log.e("WaveBridge", "attachProjection failed", e);
                captureReady = false;
                captureError = friendlyCaptureError(e);
                currentMessage = captureError;
            }
        }
        sendCaptureFlag();
        publishState(currentState, currentMessage);
    }

    private AudioRecord createCaptureRecord(AudioPlaybackCaptureConfiguration cfg, int sampleRate) {
        AudioRecord rec = null;
        try {
            int minBuf = AudioRecord.getMinBufferSize(
                    sampleRate, AudioFormat.CHANNEL_IN_STEREO, AudioFormat.ENCODING_PCM_16BIT);
            if (minBuf <= 0) minBuf = CAPTURE_BYTES;
            int chunkBytes = (sampleRate / 50) * CHANNELS * 2;
            rec = new AudioRecord.Builder()
                    .setAudioFormat(new AudioFormat.Builder()
                            .setEncoding(AudioFormat.ENCODING_PCM_16BIT)
                            .setSampleRate(sampleRate)
                            .setChannelMask(AudioFormat.CHANNEL_IN_STEREO)
                            .build())
                    .setBufferSizeInBytes(Math.max(minBuf * 2, chunkBytes * 4))
                    .setAudioPlaybackCaptureConfig(cfg)
                    .build();
            if (rec.getState() == AudioRecord.STATE_INITIALIZED) {
                return rec;
            }
            rec.release();
            return null;
        } catch (Exception e) {
            Log.w("WaveBridge", "createCaptureRecord failed at " + sampleRate + " Hz", e);
            if (rec != null) {
                try { rec.release(); } catch (Exception ignored) {}
            }
            return null;
        }
    }

    private static String friendlyCaptureError(Exception e) {
        String msg = e.getMessage();
        if (msg != null && !msg.isEmpty()) {
            if (msg.contains("缺少录音权限") || msg.contains("RECORD_AUDIO")) {
                return "需要录音权限（仅用于内录，不会开启麦克风）";
            }
            return "捕获启动失败：" + msg;
        }
        return "捕获启动失败：" + e.getClass().getSimpleName();
    }

    private void captureLoop(AudioRecord rec, int sampleRate) {
        Process.setThreadPriority(Process.THREAD_PRIORITY_URGENT_AUDIO);
        int chunkBytes = (sampleRate / 50) * CHANNELS * 2;
        byte[] packet = new byte[10 + chunkBytes];
        packet[0] = FRAME_AUDIO;
        writeInt32BE(packet, 5, sampleRate);
        packet[9] = CHANNELS;

        while (running && recorder == rec) {
            int n = rec.read(packet, 10, chunkBytes, AudioRecord.READ_BLOCKING);
            if (n < 0) break;
            if (n == 0 || !modeNeedsCapture(currentMode) || activeOut == null) continue;
            txAnalyzer.push(packet, 10, n, CHANNELS, sampleRate);
            writeInt32BE(packet, 1, 5 + n);
            writeRaw(packet, 10 + n);
            updateBitrate(10 + n);
            activeSampleRate = sampleRate;
            activeChannels = CHANNELS;
        }
    }

    private void releaseCapture() {
        synchronized (captureLock) {
            captureReady = false;
            AudioRecord rec = recorder;
            recorder = null;
            if (rec != null) {
                try { rec.stop(); } catch (Exception ignored) {}
            }
            Thread t = captureThread;
            captureThread = null;
            if (t != null) {
                try { t.join(300); } catch (InterruptedException ignored) {}
            }
            if (rec != null) {
                try { rec.release(); } catch (Exception ignored) {}
            }
            MediaProjection mp = projection;
            projection = null;
            if (mp != null) {
                try {
                    if (projectionCallback != null) mp.unregisterCallback(projectionCallback);
                    mp.stop();
                } catch (Exception ignored) {}
            }
            projectionCallback = null;
            txAnalyzer.reset();
        }
    }

    private void sendCaptureFlag() {
        if (activeOut != null) sendFrame(FRAME_CAPTURE, new byte[]{(byte) (captureReady ? 1 : 0)}, 0, 1);
    }

    // =========================================================================
    // Connection loop
    // =========================================================================

    private void sessionLoop(String host) {
        Process.setThreadPriority(Process.THREAD_PRIORITY_URGENT_AUDIO);
        int retryDelayMs = 1500;
        try {
            while (running) {
                Socket sock = null;
                RxPlayer player = null;
                Thread pinger = null;
                try {
                    publishState(retryDelayMs > 1500 ? State.RECONNECTING : State.CONNECTING,
                            "正在连接 " + host + ":" + PORT);

                    sock = openTunedSocket(host);
                    sock.setSoTimeout(READ_TIMEOUT_MS);
                    activeSocket = sock;
                    OutputStream out = sock.getOutputStream();
                    InputStream in = sock.getInputStream();

                    byte[] magic = MAGIC.getBytes(StandardCharsets.UTF_8);
                    byte[] hs = new byte[2 + magic.length + 2];
                    hs[0] = (byte) (magic.length >>> 8);
                    hs[1] = (byte) magic.length;
                    System.arraycopy(magic, 0, hs, 2, magic.length);
                    hs[2 + magic.length] = modeToWire(desiredMode);
                    hs[3 + magic.length] = (byte) (captureReady ? 1 : 0);
                    synchronized (writeLock) {
                        out.write(hs);
                        out.flush();
                        lastSendMs = SystemClock.elapsedRealtime();
                        activeOut = out;
                    }
                    sendPeerInfo();
                    lastSentPlaybackState = -1;
                    sendPlaybackStateIfChanged(true);

                    final Socket pingSock = sock;
                    pinger = new Thread(() -> pingLoop(pingSock), "WaveBridge-ping");
                    pinger.setDaemon(true);
                    pinger.start();

                    retryDelayMs = 1500;
                    streamStartElapsedMs = SystemClock.elapsedRealtime();
                    synchronized (rateLock) {
                        bytesSinceRateMark = 0L;
                        rateMarkMs = streamStartElapsedMs;
                    }
                    smoothedBitrateKbps = 0.0;
                    rxBufferMs = 0;
                    rxAnalyzer.reset();

                    byte[] hdr = new byte[5];
                    byte[] buf = new byte[16384];
                    while (running) {
                        readExact(in, hdr, 0, 5);
                        int len = readInt32BE(hdr, 1);
                        if (len < 0 || len > MAX_FRAME_BYTES) throw new IOException("电脑端数据格式错误");
                        if (len > buf.length) buf = new byte[Math.min(MAX_FRAME_BYTES, Math.max(len, buf.length * 2))];
                        readExact(in, buf, 0, len);

                        switch (hdr[0]) {
                            case FRAME_AUDIO: {
                                if (len < 5 || MODE_PHONE_TO_PC.equals(currentMode)) break;
                                updateBitrate(len + 5);
                                int rate = readInt32BE(buf, 0);
                                int ch = buf[4];
                                if (rate < 8000 || rate > 192000 || (ch != 1 && ch != 2)) break;
                                activeSampleRate = rate;
                                activeChannels = ch;
                                if (player == null || player.rate != rate || player.channels != ch) {
                                    if (player != null) player.release();
                                    player = new RxPlayer(rate, ch, latencyPreset);
                                    activePlayer = player;
                                }
                                int pending = 0;
                                try { pending = in.available(); } catch (IOException ignored) {}
                                rxAnalyzer.push(buf, 5, len - 5, ch, rate);
                                player.write(buf, 5, len - 5, pending);
                                rxBufferMs = player.getBufferedMs();
                                break;
                            }
                            case FRAME_STATE: {
                                if (len < 2) break;
                                String mode = modeFromWire(buf[0]);
                                pcEchoIsolated = buf[1] != 0;
                                pcCaptureName = new String(buf, 2, len - 2, StandardCharsets.UTF_8);
                                currentMode = mode;
                                desiredMode = mode;
                                if (MODE_PHONE_TO_PC.equals(mode) && player != null) {
                                    player.release();
                                    player = null;
                                    activePlayer = null;
                                    rxBufferMs = 0;
                                    rxAnalyzer.reset();
                                }
                                if (!modeNeedsCapture(mode)) txAnalyzer.reset();
                                sendPlaybackStateIfChanged(true);
                                publishState(State.STREAMING, streamingMessage(host));
                                break;
                            }
                            case FRAME_MEDIA:
                                if (len >= 1) dispatchMediaKey(buf[0]);
                                break;
                            case FRAME_PEER_INFO:
                                if (len > 0) {
                                    String raw = new String(buf, 0, len, StandardCharsets.UTF_8).trim();
                                    int sep = raw.indexOf('|');
                                    pcDeviceName = sep >= 0 ? raw.substring(0, sep).trim() : raw;
                                    pcAppVersion = sep >= 0 ? raw.substring(sep + 1).trim() : "";
                                    publishState(currentState, currentMessage);
                                }
                                break;
                            case FRAME_CONFIG:
                                if (len >= 3) {
                                    int lat = buf[0] & 0xFF;
                                    int vol = buf[1] & 0xFF;
                                    int muted = buf[2] & 0xFF;
                                    if (lat <= LATENCY_STABLE) {
                                        latencyPreset = lat;
                                        if (player != null) player.setLatencyPreset(lat);
                                    }
                                    if (vol <= 100) pcVolumePct = vol;
                                    if (muted <= 1) pcMuted = muted != 0;
                                    configSynced = true;
                                    publishState(currentState, currentMessage);
                                }
                                break;
                            default:
                                break; // PING and unknown frames
                        }
                    }
                } catch (Exception e) {
                    if (!running) break;
                    if (!autoReconnect) {
                        publishState(State.ERROR, "连接断开：" + friendlyError(e));
                        break;
                    }
                    publishState(State.RECONNECTING, "连接中断，正在重连…");
                    try { Thread.sleep(retryDelayMs); } catch (InterruptedException ie) { break; }
                    retryDelayMs = Math.min(5000, retryDelayMs + 1000);
                } finally {
                    synchronized (writeLock) {
                        activeOut = null;
                    }
                    closeQuietly(sock);
                    if (activeSocket == sock) activeSocket = null;
                    if (pinger != null) pinger.interrupt();
                    if (player != null) player.release();
                    activePlayer = null;
                    rxBufferMs = 0;
                    smoothedBitrateKbps = 0.0;
                    rxAnalyzer.reset();
                }
            }
        } finally {
            running = false;
            streamStartElapsedMs = 0L;
            if (currentState != State.ERROR) publishState(State.IDLE, "已停止同步");
            mainHandler.post(this::stopSelf);
        }
    }

    private String streamingMessage(String host) {
        if (MODE_PC_TO_PHONE.equals(currentMode)) return "电脑 → 手机 · " + host;
        if (MODE_BIDIRECTIONAL.equals(currentMode)) return "双向同步 · " + host;
        return "手机 → 电脑 · " + host;
    }

    private void pingLoop(Socket sock) {
        byte[] ping = new byte[]{FRAME_PING, 0, 0, 0, 0};
        while (running && activeSocket == sock) {
            try {
                Thread.sleep(250);
            } catch (InterruptedException e) {
                return;
            }
            if (SystemClock.elapsedRealtime() - lastSendMs >= PING_INTERVAL_MS) writeRaw(ping, ping.length);
            sendPlaybackStateIfChanged(false);
        }
    }

    private void sendPlaybackStateIfChanged(boolean force) {
        if (activeOut == null || !modeNeedsCapture(currentMode)) return;
        int state;
        if (MODE_PHONE_TO_PC.equals(currentMode)) {
            AudioManager am = (AudioManager) getSystemService(AUDIO_SERVICE);
            state = (am != null && am.isMusicActive()) ? 1 : 0;
        } else {
            // In Bidirectional mode our own RxPlayer plays on USAGE_MEDIA, so let Desktop
            // determine phone playback state from the excludeUid-captured PCM signal.
            state = 2;
        }
        if (force || state != lastSentPlaybackState) {
            lastSentPlaybackState = state;
            sendFrame(FRAME_PLAYBACK_STATE, new byte[]{(byte) state}, 0, 1);
        }
    }

    private void sendFrame(byte type, byte[] payload, int off, int len) {
        byte[] f = new byte[5 + len];
        f[0] = type;
        writeInt32BE(f, 1, len);
        System.arraycopy(payload, off, f, 5, len);
        try {
            controlExecutor.execute(() -> writeRaw(f, f.length));
        } catch (RejectedExecutionException ignored) {}
    }

    private void writeRaw(byte[] buf, int len) {
        synchronized (writeLock) {
            OutputStream out = activeOut;
            if (out == null) return;
            try {
                out.write(buf, 0, len);
                lastSendMs = SystemClock.elapsedRealtime();
            } catch (IOException e) {
                activeOut = null;
                closeQuietly(activeSocket);
            }
        }
    }

    private void dispatchMediaKey(int b) {
        int key = b == 1 ? KeyEvent.KEYCODE_MEDIA_PLAY_PAUSE
                : b == 2 ? KeyEvent.KEYCODE_MEDIA_NEXT
                : b == 3 ? KeyEvent.KEYCODE_MEDIA_PREVIOUS
                : 0;
        if (key == 0) return;
        AudioManager am = (AudioManager) getSystemService(AUDIO_SERVICE);
        if (am == null) return;
        am.dispatchMediaKeyEvent(new KeyEvent(KeyEvent.ACTION_DOWN, key));
        am.dispatchMediaKeyEvent(new KeyEvent(KeyEvent.ACTION_UP, key));
        // Report updated playback state promptly after media key dispatch.
        mainHandler.postDelayed(() -> sendPlaybackStateIfChanged(false), 150L);
        mainHandler.postDelayed(() -> sendPlaybackStateIfChanged(false), 450L);
    }

    // =========================================================================
    // PC -> Phone playback with an adaptive jitter buffer
    // =========================================================================

    /**
     * Playback starts after RX_PREFILL_MS of audio is queued; after an underrun a short silence
     * cushion is re-inserted; when queued audio (track + socket) exceeds RX_MAX_LATENCY_MS old
     * samples are dropped back to RX_TARGET_LATENCY_MS so latency stays bounded.
     */
    private static final class RxPlayer {
        final int rate;
        final int channels;
        private final int bytesPerFrame;
        private final int underrunFrames;
        private final byte[] maxSilence;
        private final AudioTrack track;
        private volatile int prefillFrames;
        private volatile int targetFrames;
        private volatile int maxFrames;
        private int framesWritten; // wraps like getPlaybackHeadPosition(), so use int differences
        private boolean started;

        RxPlayer(int rate, int channels, int preset) {
            this.rate = rate;
            this.channels = channels;
            bytesPerFrame = channels * 2;
            underrunFrames = Math.max(1, rate / 200);
            int maxPrefill = (int) ((long) rate * 150 / 1000L);
            maxSilence = new byte[maxPrefill * bytesPerFrame];
            setLatencyPreset(preset);

            int chMask = channels == 1 ? AudioFormat.CHANNEL_OUT_MONO : AudioFormat.CHANNEL_OUT_STEREO;
            int minBuf = AudioTrack.getMinBufferSize(rate, chMask, AudioFormat.ENCODING_PCM_16BIT);
            int capacityBytes = (int) ((long) rate * RX_TRACK_CAPACITY_MS / 1000L) * bytesPerFrame;
            track = new AudioTrack.Builder()
                    .setAudioAttributes(new AudioAttributes.Builder()
                            .setUsage(AudioAttributes.USAGE_MEDIA)
                            .setContentType(AudioAttributes.CONTENT_TYPE_MUSIC)
                            .build())
                    .setAudioFormat(new AudioFormat.Builder()
                            .setEncoding(AudioFormat.ENCODING_PCM_16BIT)
                            .setSampleRate(rate)
                            .setChannelMask(chMask)
                            .build())
                    .setBufferSizeInBytes(Math.max(minBuf * 2, capacityBytes))
                    .setTransferMode(AudioTrack.MODE_STREAM)
                    .build();
            if (track.getState() != AudioTrack.STATE_INITIALIZED) {
                track.release();
                throw new IllegalStateException("音频播放初始化失败");
            }
        }

        void setLatencyPreset(int preset) {
            int prefillMs;
            int targetMs;
            int maxMs;
            if (preset == LATENCY_LOW) {
                prefillMs = 40;
                targetMs = 65;
                maxMs = 140;
            } else if (preset == LATENCY_STABLE) {
                prefillMs = 120;
                targetMs = 200;
                maxMs = 450;
            } else {
                prefillMs = 60;
                targetMs = 90;
                maxMs = 200;
            }
            prefillFrames = (int) ((long) rate * prefillMs / 1000L);
            targetFrames = (int) ((long) rate * targetMs / 1000L);
            maxFrames = (int) ((long) rate * maxMs / 1000L);
        }

        int getBufferedMs() {
            if (!started) return 0;
            int queued = Math.max(0, framesWritten - track.getPlaybackHeadPosition());
            return (int) ((long) queued * 1000L / Math.max(1, rate));
        }

        void write(byte[] buf, int off, int len, int pendingSocketBytes) {
            int frames = len / bytesPerFrame;
            if (frames <= 0) return;

            int pFrames = prefillFrames;
            int tFrames = targetFrames;
            int mFrames = maxFrames;

            if (!started) {
                track.write(buf, off, frames * bytesPerFrame, AudioTrack.WRITE_BLOCKING);
                framesWritten += frames;
                if (framesWritten >= pFrames) {
                    track.play();
                    started = true;
                }
                return;
            }

            int queued = Math.max(0, framesWritten - track.getPlaybackHeadPosition());
            if (queued < underrunFrames) {
                int pad = Math.min(pFrames - queued, maxSilence.length / bytesPerFrame);
                if (pad > 0) {
                    track.write(maxSilence, 0, pad * bytesPerFrame, AudioTrack.WRITE_BLOCKING);
                    framesWritten += pad;
                    queued += pad;
                }
            }

            int totalQueued = queued + pendingSocketBytes / bytesPerFrame + frames;
            int skip = totalQueued > mFrames ? Math.min(frames, totalQueued - tFrames) : 0;
            int toWrite = frames - skip;
            if (toWrite > 0) {
                track.write(buf, off + skip * bytesPerFrame, toWrite * bytesPerFrame, AudioTrack.WRITE_BLOCKING);
                framesWritten += toWrite;
            }
        }

        void release() {
            try {
                if (track.getPlayState() == AudioTrack.PLAYSTATE_PLAYING) track.pause();
                track.flush();
            } catch (Exception ignored) {}
            try { track.release(); } catch (Exception ignored) {}
        }
    }

    // =========================================================================
    // Helpers
    // =========================================================================

    private static Socket openTunedSocket(String host) throws IOException {
        Socket sock = new Socket();
        sock.setTcpNoDelay(true);
        sock.setKeepAlive(true);
        sock.setSendBufferSize(32768);
        sock.setReceiveBufferSize(65536);
        try { sock.setTrafficClass(0x10); } catch (Exception ignored) {}
        sock.connect(new InetSocketAddress(host, PORT), 5000);
        return sock;
    }

    private static void readExact(InputStream in, byte[] buf, int off, int len) throws IOException {
        int read = 0;
        while (read < len) {
            int k = in.read(buf, off + read, len - read);
            if (k < 0) throw new EOFException("电脑端结束了连接");
            read += k;
        }
    }

    private static int readInt32BE(byte[] b, int o) {
        return ((b[o] & 0xFF) << 24)
                | ((b[o + 1] & 0xFF) << 16)
                | ((b[o + 2] & 0xFF) << 8)
                | (b[o + 3] & 0xFF);
    }

    private static void writeInt32BE(byte[] b, int o, int v) {
        b[o] = (byte) (v >>> 24);
        b[o + 1] = (byte) (v >>> 16);
        b[o + 2] = (byte) (v >>> 8);
        b[o + 3] = (byte) v;
    }

    private void publishState(State state, String message) {
        currentState = state;
        currentMessage = message;
        String mode = currentMode;
        String host = currentHost;

        if (state != State.IDLE && running) {
            updateNotification(isCaptureNeeded() ? "需要授权捕获手机声音" : message);
        }

        if (uiListener != null) {
            mainHandler.post(() -> {
                StateListener l = uiListener;
                if (l != null) l.onStateChanged(state, mode, host, message);
            });
        }
    }

    private Notification buildNotification(String text) {
        Intent openIntent = new Intent(this, MainActivity.class);
        PendingIntent openPi = PendingIntent.getActivity(
                this, 0, openIntent, PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT);

        Intent stopIntent = new Intent(this, StreamService.class);
        stopIntent.setAction(ACTION_STOP);
        PendingIntent stopPi = PendingIntent.getService(
                this, 1, stopIntent, PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT);

        return new Notification.Builder(this, CHANNEL_ID)
                .setContentTitle("WaveBridge")
                .setContentText(text)
                .setSmallIcon(R.drawable.ic_stat_wavebridge)
                .setContentIntent(openPi)
                .setOngoing(true)
                .addAction(new Notification.Action.Builder(null, "停止", stopPi).build())
                .build();
    }

    private void updateNotification(String text) {
        NotificationManager nm = (NotificationManager) getSystemService(NOTIFICATION_SERVICE);
        if (nm != null) {
            nm.notify(NOTIFY_ID, buildNotification(text));
        }
    }

    private void createChannel() {
        NotificationManager nm = (NotificationManager) getSystemService(NOTIFICATION_SERVICE);
        if (nm != null) {
            NotificationChannel ch = new NotificationChannel(
                    CHANNEL_ID, "WaveBridge 音频同步", NotificationManager.IMPORTANCE_LOW);
            ch.setShowBadge(false);
            nm.createNotificationChannel(ch);
        }
    }

    private void stopStreamingAndSelf() {
        running = false;
        closeQuietly(activeSocket);
        releaseCapture();
        stopForeground(STOP_FOREGROUND_REMOVE);
        stopSelf();
    }

    private static void closeQuietly(Socket s) {
        if (s != null) {
            try { s.close(); } catch (Exception ignored) {}
        }
    }

    private static String friendlyError(Exception e) {
        String msg = e.getMessage();
        if (msg == null || msg.isEmpty()) return e.getClass().getSimpleName();
        if (msg.contains("ECONNREFUSED")) return "电脑端未启动或端口未开放";
        if (msg.contains("EHOSTUNREACH") || msg.contains("ENETUNREACH")) return "无法访问该局域网地址";
        if (msg.contains("timed out") || msg.contains("Timeout")) return "连接超时，请检查 Wi‑Fi 与防火墙";
        return msg;
    }

    @Override
    public void onDestroy() {
        running = false;
        closeQuietly(activeSocket);
        Thread t = sessionThread;
        if (t != null) t.interrupt();
        controlExecutor.shutdownNow();
        releaseCapture();
        releaseLocks();
        streamStartElapsedMs = 0L;
        captureError = "";
        if (currentState != State.ERROR) currentState = State.IDLE;
        StateListener listener = uiListener;
        if (listener != null) {
            State finalState = currentState;
            String mode = currentMode;
            String host = currentHost;
            String msg = currentMessage;
            mainHandler.post(() -> {
                StateListener l = uiListener;
                if (l != null) l.onStateChanged(finalState, mode, host, msg);
            });
        }
        super.onDestroy();
    }

    @Override
    public IBinder onBind(Intent intent) {
        return null;
    }
}
