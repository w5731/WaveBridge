package com.wavebridge.mobile;

import android.Manifest;
import android.app.Activity;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.graphics.Color;
import android.graphics.Insets;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.media.projection.MediaProjectionManager;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.os.PowerManager;
import android.os.SystemClock;
import android.provider.Settings;
import android.text.Editable;
import android.text.TextWatcher;
import android.util.TypedValue;
import android.view.HapticFeedbackConstants;
import android.view.View;
import android.view.WindowInsets;
import android.view.inputmethod.EditorInfo;
import android.widget.EditText;
import android.widget.HorizontalScrollView;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.SeekBar;
import android.widget.Switch;
import android.widget.TextView;

import java.net.Inet4Address;
import java.net.InetAddress;
import java.net.NetworkInterface;
import java.util.ArrayList;
import java.util.Enumeration;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;

public class MainActivity extends Activity implements StreamService.StateListener {
    private static final int CAPTURE_REQUEST = 901;
    private static final int RECORD_AUDIO_REQUEST = 902;
    private static final String PREF_HOST = "host";
    private static final String PREF_RECENTS = "recent_hosts";
    private static final String PREF_AUTO_RECONNECT = "auto_reconnect";
    private static final String PREF_MODE = "stream_mode";
    private static final String PREF_LATENCY = "latency_preset";

    private TextView tvAppVersion;
    private TextView tvLocalWifiIp;

    private TextView tabPhoneToPc;
    private TextView tabPcToPhone;
    private TextView tabBidirectional;

    private LinearLayout statusCard;
    private View statusDotHalo;
    private View statusDot;
    private TextView tvStatusTitle;
    private TextView tvStateBadge;
    private TextView tvSessionMeta;
    private BridgeFlowView bridgeFlow;
    private WaveVisualizerView waveVisualizer;
    private TextView tvStatusDetail;

    private EditText etHost;
    private ImageView btnClearHost;
    private TextView tvHostError;
    private TextView tvDiscoveryState;
    private HorizontalScrollView recentScroll;
    private LinearLayout recentContainer;

    private LinearLayout btnAction;
    private ImageView ivActionIcon;
    private TextView tvActionLabel;

    private TextView tvLatencyHint;
    private TextView tabLatLow;
    private TextView tabLatBalanced;
    private TextView tabLatStable;

    private LinearLayout rowPcVolume;
    private ImageView btnPcMute;
    private SeekBar seekPcVolume;
    private TextView tvPcVolumePct;
    private TextView tvPcVolumeHint;

    private TextView tvBatteryStatus;
    private ImageView ivBatteryChevron;
    private Switch swReconnect;
    private TextView tvFooterInfo;

    private final LanDiscoverer discoverer = new LanDiscoverer();
    private final Map<String, String> discoveredDevices = new LinkedHashMap<>();

    // Auto-discovery is ON by default; only disabled when the user manually edits the IP input.
    private boolean manualHostMode = false;
    private boolean programmaticTextEdit = false;
    private boolean syncingControlsFromService = false;
    private boolean draggingPcVolume = false;

    private String selectedMode = StreamService.MODE_PHONE_TO_PC;
    private int selectedLatency = StreamService.LATENCY_BALANCED;
    private String appVersion = "1.0.0";

    private final Handler uiHandler = new Handler(Looper.getMainLooper());
    private final float[] spectrum = new float[SpectrumAnalyzer.BANDS];
    private boolean tickerRunning;
    // Capture permission is requested at most once per "capture needed" episode.
    private boolean capturePromptShown;
    private boolean pendingStart;
    private boolean pendingCaptureAfterMicPerm;
    private String localCaptureHint = "";

    private final Runnable uiTicker = new Runnable() {
        @Override
        public void run() {
            if (!tickerRunning) return;
            StreamService.State st = StreamService.getCurrentState();
            boolean streaming = st == StreamService.State.STREAMING;
            boolean connecting = st == StreamService.State.CONNECTING || st == StreamService.State.RECONNECTING;

            StreamService.copySpectrum(spectrum);
            waveVisualizer.updateLevels(streaming, spectrum);
            bridgeFlow.advanceAnimation(streaming ? 0.036f : 0.022f);

            if (streaming) {
                long start = StreamService.getStreamStartElapsedMs();
                if (start > 0) {
                    long sec = Math.max(0L, (SystemClock.elapsedRealtime() - start) / 1000L);
                    tvSessionMeta.setText(formatDuration(sec));
                }
                updateStreamingTelemetryLine();
                uiHandler.postDelayed(this, 33L);
            } else if (connecting) {
                uiHandler.postDelayed(this, 40L);
            } else {
                tickerRunning = false;
            }
        }
    };

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        setContentView(R.layout.activity_main);
        applyEdgeToEdgeInsets();

        appVersion = resolveAppVersion();

        if (Build.VERSION.SDK_INT >= 33 &&
                checkSelfPermission("android.permission.POST_NOTIFICATIONS") != PackageManager.PERMISSION_GRANTED) {
            requestPermissions(new String[]{"android.permission.POST_NOTIFICATIONS"}, 77);
        }

        tvAppVersion = findViewById(R.id.tvAppVersion);
        tvLocalWifiIp = findViewById(R.id.tvLocalWifiIp);

        tabPhoneToPc = findViewById(R.id.tabPhoneToPc);
        tabPcToPhone = findViewById(R.id.tabPcToPhone);
        tabBidirectional = findViewById(R.id.tabBidirectional);

        statusCard = findViewById(R.id.statusCard);
        statusDotHalo = findViewById(R.id.statusDotHalo);
        statusDot = findViewById(R.id.statusDot);
        tvStatusTitle = findViewById(R.id.tvStatusTitle);
        tvStateBadge = findViewById(R.id.tvStateBadge);
        tvSessionMeta = findViewById(R.id.tvSessionMeta);
        bridgeFlow = findViewById(R.id.bridgeFlow);
        waveVisualizer = findViewById(R.id.waveVisualizer);
        tvStatusDetail = findViewById(R.id.tvStatusDetail);

        etHost = findViewById(R.id.etHost);
        btnClearHost = findViewById(R.id.btnClearHost);
        tvHostError = findViewById(R.id.tvHostError);
        tvDiscoveryState = findViewById(R.id.tvDiscoveryState);
        recentScroll = findViewById(R.id.recentScroll);
        recentContainer = findViewById(R.id.recentContainer);

        btnAction = findViewById(R.id.btnAction);
        ivActionIcon = findViewById(R.id.ivActionIcon);
        tvActionLabel = findViewById(R.id.tvActionLabel);

        tvLatencyHint = findViewById(R.id.tvLatencyHint);
        tabLatLow = findViewById(R.id.tabLatLow);
        tabLatBalanced = findViewById(R.id.tabLatBalanced);
        tabLatStable = findViewById(R.id.tabLatStable);

        rowPcVolume = findViewById(R.id.rowPcVolume);
        btnPcMute = findViewById(R.id.btnPcMute);
        seekPcVolume = findViewById(R.id.seekPcVolume);
        tvPcVolumePct = findViewById(R.id.tvPcVolumePct);
        tvPcVolumeHint = findViewById(R.id.tvPcVolumeHint);

        tvBatteryStatus = findViewById(R.id.tvBatteryStatus);
        ivBatteryChevron = findViewById(R.id.ivBatteryChevron);
        swReconnect = findViewById(R.id.swReconnect);
        tvFooterInfo = findViewById(R.id.tvFooterInfo);

        tvAppVersion.setText("v" + appVersion);
        tvFooterInfo.setText("WaveBridge v" + appVersion + " · " + getString(R.string.footer_privacy));

        SharedPreferences prefs = getPreferences(MODE_PRIVATE);
        selectedMode = prefs.getString(PREF_MODE, StreamService.MODE_PHONE_TO_PC);
        if (!StreamService.MODE_PC_TO_PHONE.equals(selectedMode)
                && !StreamService.MODE_BIDIRECTIONAL.equals(selectedMode)) {
            selectedMode = StreamService.MODE_PHONE_TO_PC;
        }
        selectedLatency = Math.max(StreamService.LATENCY_LOW,
                Math.min(StreamService.LATENCY_STABLE, prefs.getInt(PREF_LATENCY, StreamService.LATENCY_BALANCED)));

        swReconnect.setChecked(prefs.getBoolean(PREF_AUTO_RECONNECT, true));
        swReconnect.setOnCheckedChangeListener((btn, isChecked) ->
                prefs.edit().putBoolean(PREF_AUTO_RECONNECT, isChecked).apply());

        // Pre-fill last used host subtly if present, while keeping auto-discovery active so any live PC overrides it.
        String savedHost = prefs.getString(PREF_HOST, "");
        if (!savedHost.isEmpty()) {
            setHostTextProgrammatically(savedHost);
        }
        updateClearButtonVisibility();

        etHost.addTextChangedListener(new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence s, int start, int count, int after) {}
            @Override public void onTextChanged(CharSequence s, int start, int before, int count) {}
            @Override
            public void afterTextChanged(Editable s) {
                updateClearButtonVisibility();
                tvHostError.setVisibility(View.GONE);
                if (programmaticTextEdit) return;
                String current = s.toString().trim();
                if (current.isEmpty()) {
                    manualHostMode = false;
                    startAutoDiscoveryIfAllowed();
                } else {
                    manualHostMode = true;
                    discoverer.stop();
                    updateDiscoveryStateUi("手动输入 · 重新搜索", R.drawable.bg_pill_neutral, R.color.text_primary);
                }
                renderHostChips();
                refreshBridgePreview();
            }
        });

        etHost.setOnEditorActionListener((v, actionId, event) -> {
            if (actionId == EditorInfo.IME_ACTION_DONE && !StreamService.isServiceActive()) {
                startSelectedMode();
                return true;
            }
            return false;
        });

        btnClearHost.setOnClickListener(v -> {
            if (StreamService.isServiceActive()) return;
            v.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY);
            manualHostMode = false;
            setHostTextProgrammatically("");
            tvHostError.setVisibility(View.GONE);
            discoveredDevices.clear();
            renderHostChips();
            refreshBridgePreview();
            startAutoDiscoveryIfAllowed();
        });

        tvDiscoveryState.setOnClickListener(v -> {
            if (StreamService.isServiceActive()) return;
            v.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY);
            manualHostMode = false;
            discoveredDevices.clear();
            renderHostChips();
            startAutoDiscoveryIfAllowed();
        });

        tabPhoneToPc.setOnClickListener(v -> {
            v.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY);
            selectDirection(StreamService.MODE_PHONE_TO_PC);
        });
        tabPcToPhone.setOnClickListener(v -> {
            v.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY);
            selectDirection(StreamService.MODE_PC_TO_PHONE);
        });
        tabBidirectional.setOnClickListener(v -> {
            v.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY);
            selectDirection(StreamService.MODE_BIDIRECTIONAL);
        });

        tabLatLow.setOnClickListener(v -> {
            v.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY);
            selectLatency(StreamService.LATENCY_LOW);
        });
        tabLatBalanced.setOnClickListener(v -> {
            v.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY);
            selectLatency(StreamService.LATENCY_BALANCED);
        });
        tabLatStable.setOnClickListener(v -> {
            v.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY);
            selectLatency(StreamService.LATENCY_STABLE);
        });

        btnPcMute.setOnClickListener(v -> {
            if (!canControlPcVolume()) return;
            v.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY);
            boolean nextMuted = !StreamService.isPcMuted();
            sendConfigToService(-1, -1, nextMuted ? 1 : 0);
        });

        seekPcVolume.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override
            public void onProgressChanged(SeekBar seekBar, int progress, boolean fromUser) {
                if (!fromUser || syncingControlsFromService) return;
                tvPcVolumePct.setText(progress + "%");
            }

            @Override
            public void onStartTrackingTouch(SeekBar seekBar) {
                draggingPcVolume = true;
            }

            @Override
            public void onStopTrackingTouch(SeekBar seekBar) {
                draggingPcVolume = false;
                if (!canControlPcVolume()) return;
                int vol = seekBar.getProgress();
                int unmuteIfDragging = (StreamService.isPcMuted() && vol > 0) ? 0 : -1;
                sendConfigToService(-1, vol, unmuteIfDragging);
            }
        });

        btnAction.setOnClickListener(v -> {
            v.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY);
            if (StreamService.isServiceActive()) {
                stopSync();
            } else {
                startSelectedMode();
            }
        });

        findViewById(R.id.rowBattery).setOnClickListener(v -> openBatterySettings());

        updateDirectionTabsUi();
        updateLatencyTabsUi();
        renderHostChips();
    }

    private void applyEdgeToEdgeInsets() {
        final View content = findViewById(R.id.rootContent);
        if (content == null) return;
        final int baseLeft = content.getPaddingLeft();
        final int baseTop = content.getPaddingTop();
        final int baseRight = content.getPaddingRight();
        final int baseBottom = content.getPaddingBottom();

        content.setOnApplyWindowInsetsListener((v, insets) -> {
            int top;
            int bottom;
            int left;
            int right;
            if (Build.VERSION.SDK_INT >= 30) {
                Insets bars = insets.getInsets(
                        WindowInsets.Type.systemBars()
                                | WindowInsets.Type.displayCutout()
                                | WindowInsets.Type.ime());
                top = bars.top;
                bottom = bars.bottom;
                left = bars.left;
                right = bars.right;
            } else {
                top = insets.getSystemWindowInsetTop();
                bottom = insets.getSystemWindowInsetBottom();
                left = insets.getSystemWindowInsetLeft();
                right = insets.getSystemWindowInsetRight();
            }
            v.setPadding(baseLeft + left, baseTop + top, baseRight + right, baseBottom + bottom);
            return insets;
        });
        content.requestApplyInsets();
    }

    private String resolveAppVersion() {
        try {
            String v = getPackageManager().getPackageInfo(getPackageName(), 0).versionName;
            if (v != null && !v.isEmpty()) return v;
        } catch (Exception ignored) {}
        return "1.0.0";
    }

    private void updateClearButtonVisibility() {
        boolean show = !StreamService.isServiceActive() && etHost.getText().length() > 0;
        btnClearHost.setVisibility(show ? View.VISIBLE : View.GONE);
    }

    private void selectDirection(String mode) {
        selectedMode = mode;
        getPreferences(MODE_PRIVATE).edit().putString(PREF_MODE, mode).apply();
        updateDirectionTabsUi();

        if (StreamService.isServiceActive()) {
            Intent svc = new Intent(this, StreamService.class);
            svc.setAction(StreamService.ACTION_SET_MODE);
            svc.putExtra("mode", mode);
            startService(svc);
            if (StreamService.modeNeedsCapture(mode) && !StreamService.isCaptureReady()) {
                requestCapturePermission();
            }
            return;
        }

        applyStateUi(
                StreamService.getCurrentState(),
                StreamService.getCurrentMode(),
                StreamService.getCurrentHost(),
                StreamService.getCurrentMessage());
    }

    private void selectLatency(int preset) {
        selectedLatency = Math.max(StreamService.LATENCY_LOW, Math.min(StreamService.LATENCY_STABLE, preset));
        getPreferences(MODE_PRIVATE).edit().putInt(PREF_LATENCY, selectedLatency).apply();
        updateLatencyTabsUi();

        if (StreamService.isServiceActive()) {
            sendConfigToService(selectedLatency, -1, -1);
        }
    }

    private void sendConfigToService(int latencyPreset, int pcVolumePct, int pcMuted) {
        Intent svc = new Intent(this, StreamService.class);
        svc.setAction(StreamService.ACTION_SET_CONFIG);
        svc.putExtra("latencyPreset", latencyPreset);
        svc.putExtra("pcVolumePct", pcVolumePct);
        svc.putExtra("pcMuted", pcMuted);
        startService(svc);
    }

    private boolean canControlPcVolume() {
        return StreamService.getCurrentState() == StreamService.State.STREAMING
                && !StreamService.MODE_PC_TO_PHONE.equals(selectedMode);
    }

    private boolean hasRecordAudioPermission() {
        return checkSelfPermission(Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED;
    }

    private void requestCapturePermission() {
        capturePromptShown = true;
        localCaptureHint = "";
        if (!hasRecordAudioPermission()) {
            pendingCaptureAfterMicPerm = true;
            requestPermissions(new String[]{Manifest.permission.RECORD_AUDIO}, RECORD_AUDIO_REQUEST);
            return;
        }
        launchScreenCaptureIntent();
    }

    private void launchScreenCaptureIntent() {
        MediaProjectionManager mgr = (MediaProjectionManager) getSystemService(MEDIA_PROJECTION_SERVICE);
        if (mgr == null) {
            localCaptureHint = "当前系统不支持媒体音频捕获";
            refreshCurrentStateUi();
            return;
        }
        startActivityForResult(mgr.createScreenCaptureIntent(), CAPTURE_REQUEST);
    }

    private void openAppPermissionSettings() {
        try {
            Intent i = new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS);
            i.setData(Uri.parse("package:" + getPackageName()));
            startActivity(i);
        } catch (Exception ignored) {}
    }

    private void refreshCurrentStateUi() {
        applyStateUi(
                StreamService.getCurrentState(),
                StreamService.getCurrentMode(),
                StreamService.getCurrentHost(),
                StreamService.getCurrentMessage());
    }

    private void updateDirectionTabsUi() {
        styleTab(tabPhoneToPc, StreamService.MODE_PHONE_TO_PC.equals(selectedMode));
        styleTab(tabPcToPhone, StreamService.MODE_PC_TO_PHONE.equals(selectedMode));
        styleTab(tabBidirectional, StreamService.MODE_BIDIRECTIONAL.equals(selectedMode));
    }

    private void updateLatencyTabsUi() {
        styleTab(tabLatLow, selectedLatency == StreamService.LATENCY_LOW);
        styleTab(tabLatBalanced, selectedLatency == StreamService.LATENCY_BALANCED);
        styleTab(tabLatStable, selectedLatency == StreamService.LATENCY_STABLE);
        tvLatencyHint.setText(latencyHintText(selectedLatency));
    }

    private static String latencyHintText(int preset) {
        if (preset == StreamService.LATENCY_LOW) return "~90 ms · 双端同步";
        if (preset == StreamService.LATENCY_STABLE) return "~450 ms · 双端同步";
        return "~180 ms · 双端同步";
    }

    private void styleTab(TextView tab, boolean selected) {
        tab.setBackgroundResource(selected ? R.drawable.bg_segment_active : 0);
        tab.setTextColor(getColor(selected ? R.color.text_primary : R.color.text_secondary));
        tab.setTypeface(null, selected ? Typeface.BOLD : Typeface.NORMAL);
    }

    private void setHostTextProgrammatically(String ip) {
        programmaticTextEdit = true;
        etHost.setText(ip);
        etHost.setSelection(ip.length());
        programmaticTextEdit = false;
        updateClearButtonVisibility();
    }

    private void startAutoDiscoveryIfAllowed() {
        if (manualHostMode || StreamService.isServiceActive()) {
            discoverer.stop();
            return;
        }
        updateDiscoveryStateUi("自动寻找中…", R.drawable.bg_pill_neutral, R.color.text_secondary);
        discoverer.stop();

        List<String> hints = new ArrayList<>();
        String currentTyped = etHost.getText().toString().trim();
        if (!currentTyped.isEmpty()) hints.add(currentTyped);
        hints.addAll(loadRecentHosts());

        discoverer.start(this, hints, new LanDiscoverer.Callback() {
            @Override
            public void onDeviceFound(String ip, String hostName) {
                if (manualHostMode || StreamService.isServiceActive()) return;
                boolean wasEmpty = discoveredDevices.isEmpty();
                discoveredDevices.put(ip, hostName != null ? hostName : "");
                String cur = etHost.getText().toString().trim();
                if (cur.isEmpty() || wasEmpty) {
                    if (!ip.equals(cur)) {
                        setHostTextProgrammatically(ip);
                    }
                }
                String label;
                if (discoveredDevices.size() > 1) {
                    label = "● 已发现 " + discoveredDevices.size() + " 台";
                } else {
                    label = (hostName != null && !hostName.isEmpty())
                            ? "● 已发现 · " + hostName
                            : "● 已自动发现";
                }
                updateDiscoveryStateUi(label, R.drawable.bg_pill_live, R.color.status_live);
                renderHostChips();
                refreshBridgePreview();
            }

            @Override
            public void onStatusChanged(String statusLabel) {
                if (manualHostMode || StreamService.isServiceActive() || !discoveredDevices.isEmpty()) return;
                updateDiscoveryStateUi(statusLabel, R.drawable.bg_pill_neutral, R.color.text_secondary);
            }
        });
    }

    private void updateDiscoveryStateUi(String text, int bgRes, int textColorRes) {
        tvDiscoveryState.setText(text);
        tvDiscoveryState.setBackgroundResource(bgRes);
        tvDiscoveryState.setTextColor(getColor(textColorRes));
    }

    @Override
    protected void onResume() {
        super.onResume();
        StreamService.setStateListener(this);
        updateBatteryStatusUi();
        updateLocalIpHint();

        applyStateUi(
                StreamService.getCurrentState(),
                StreamService.getCurrentMode(),
                StreamService.getCurrentHost(),
                StreamService.getCurrentMessage());

        startAutoDiscoveryIfAllowed();
    }

    @Override
    protected void onPause() {
        super.onPause();
        tickerRunning = false;
        uiHandler.removeCallbacks(uiTicker);
        discoverer.stop();
        StreamService.setStateListener(null);
    }

    @Override
    public void onStateChanged(StreamService.State state, String mode, String host, String message) {
        applyStateUi(state, mode, host, message);
        // The PC (or this phone) switched to a mode that sends phone audio: ask for capture once.
        if (StreamService.isCaptureNeeded() && state == StreamService.State.STREAMING) {
            String err = StreamService.getCaptureError();
            if (!capturePromptShown && (err == null || err.isEmpty())) requestCapturePermission();
        } else if (!StreamService.isCaptureNeeded()) {
            capturePromptShown = false;
            localCaptureHint = "";
        }
        if (state == StreamService.State.IDLE || state == StreamService.State.ERROR) {
            startAutoDiscoveryIfAllowed();
        } else {
            discoverer.stop();
        }
    }

    private void refreshBridgePreview() {
        if (StreamService.isServiceActive()) return;
        String ip = etHost.getText().toString().trim();
        String pcName = discoveredDevices.get(ip);
        String pcLabel = (pcName != null && !pcName.isEmpty())
                ? pcName
                : (!ip.isEmpty() ? ip : "电脑端");
        bridgeFlow.updateState(selectedMode, false, false, false, "本机", pcLabel);
    }

    private void applyStateUi(StreamService.State state, String mode, String host, String message) {
        boolean active = (state == StreamService.State.CONNECTING
                || state == StreamService.State.STREAMING
                || state == StreamService.State.RECONNECTING);
        boolean streaming = state == StreamService.State.STREAMING;
        boolean connecting = state == StreamService.State.CONNECTING || state == StreamService.State.RECONNECTING;

        if (active && mode != null && !mode.equals(selectedMode)) {
            selectedMode = mode;
            getPreferences(MODE_PRIVATE).edit().putString(PREF_MODE, mode).apply();
        }
        if (streaming && StreamService.isConfigSynced()) {
            int syncedLat = StreamService.getLatencyPreset();
            if (syncedLat != selectedLatency) {
                selectedLatency = syncedLat;
                getPreferences(MODE_PRIVATE).edit().putInt(PREF_LATENCY, selectedLatency).apply();
            }
        }

        updateDirectionTabsUi();
        updateLatencyTabsUi();
        updatePcVolumeControlsUi(streaming);
        updateClearButtonVisibility();

        String effMode = selectedMode;
        boolean isPull = StreamService.MODE_PC_TO_PHONE.equals(effMode);
        boolean isDuplex = StreamService.MODE_BIDIRECTIONAL.equals(effMode);
        boolean captureNeeded = streaming && StreamService.isCaptureNeeded();
        String captureErr = StreamService.getCaptureError();
        boolean hasCaptureErr = captureNeeded && captureErr != null && !captureErr.isEmpty();
        boolean unisolated = streaming && isDuplex && !captureNeeded && !StreamService.isPcEchoIsolated();
        boolean warningState = captureNeeded || unisolated;

        statusCard.setBackgroundResource(streaming ? R.drawable.bg_card_active : R.drawable.bg_card);
        statusCard.setOnClickListener(null);
        statusCard.setClickable(false);

        String pcLabel = resolvePcEndpointLabel(active, host);
        bridgeFlow.updateState(effMode, streaming, connecting, warningState, "本机", pcLabel);

        int dotColor;
        boolean showHalo = false;
        switch (state) {
            case STREAMING:
                dotColor = warningState ? getColor(R.color.status_warn) : getColor(R.color.status_live);
                showHalo = true;
                tvStatusTitle.setText(isDuplex
                        ? R.string.status_streaming_duplex
                        : (isPull ? R.string.status_streaming_pull : R.string.status_streaming_push));
                tvSessionMeta.setTextColor(getColor(R.color.text_secondary));
                if (captureNeeded) {
                    if (hasCaptureErr) {
                        dotColor = getColor(R.color.status_danger);
                        tvStatusDetail.setText(captureErr);
                        tvStatusDetail.setTextColor(getColor(R.color.status_danger));
                        if (!hasRecordAudioPermission() && !shouldShowRequestPermissionRationale(Manifest.permission.RECORD_AUDIO)) {
                            statusCard.setOnClickListener(v -> openAppPermissionSettings());
                        } else {
                            statusCard.setOnClickListener(v -> requestCapturePermission());
                        }
                    } else if (!localCaptureHint.isEmpty()) {
                        tvStatusDetail.setText(localCaptureHint);
                        tvStatusDetail.setTextColor(getColor(R.color.status_warn));
                        if (!hasRecordAudioPermission() && !shouldShowRequestPermissionRationale(Manifest.permission.RECORD_AUDIO)) {
                            statusCard.setOnClickListener(v -> openAppPermissionSettings());
                        } else {
                            statusCard.setOnClickListener(v -> requestCapturePermission());
                        }
                    } else {
                        tvStatusDetail.setText("点此授权捕获手机媒体声音");
                        tvStatusDetail.setTextColor(getColor(R.color.status_warn));
                        statusCard.setOnClickListener(v -> requestCapturePermission());
                    }
                } else {
                    updateStreamingTelemetryLine();
                }
                updateDiscoveryStateUi("● 已连接 · " + pcLabel, R.drawable.bg_pill_live, R.color.status_live);
                ensureTickerRunning();
                break;
            case CONNECTING:
                dotColor = getColor(R.color.status_warn);
                showHalo = true;
                tvStatusTitle.setText(R.string.status_connecting);
                tvSessionMeta.setText("TCP " + StreamService.PORT);
                tvSessionMeta.setTextColor(getColor(R.color.text_muted));
                tvStatusDetail.setText(message != null && !message.isEmpty() ? message : "正在建立连接…");
                tvStatusDetail.setTextColor(getColor(R.color.text_secondary));
                waveVisualizer.updateLevels(false, null);
                ensureTickerRunning();
                break;
            case RECONNECTING:
                dotColor = getColor(R.color.status_warn);
                showHalo = true;
                tvStatusTitle.setText(R.string.status_reconnecting);
                tvSessionMeta.setText("重连中");
                tvSessionMeta.setTextColor(getColor(R.color.status_warn));
                tvStatusDetail.setText(message != null && !message.isEmpty() ? message : "等待电脑端响应…");
                tvStatusDetail.setTextColor(getColor(R.color.status_warn));
                waveVisualizer.updateLevels(false, null);
                ensureTickerRunning();
                break;
            case ERROR:
                dotColor = getColor(R.color.status_danger);
                tvStatusTitle.setText("连接未成功");
                tvSessionMeta.setText("TCP " + StreamService.PORT);
                tvSessionMeta.setTextColor(getColor(R.color.text_muted));
                tvStatusDetail.setText(message != null && !message.isEmpty() ? message : "请检查电脑 IP 与 Wi‑Fi");
                tvStatusDetail.setTextColor(getColor(R.color.status_danger));
                waveVisualizer.updateLevels(false, null);
                break;
            default:
                dotColor = getColor(R.color.status_idle);
                tvStatusTitle.setText(R.string.status_idle);
                tvSessionMeta.setText("TCP " + StreamService.PORT);
                tvSessionMeta.setTextColor(getColor(R.color.text_muted));
                tvStatusDetail.setText(!localCaptureHint.isEmpty()
                        ? localCaptureHint
                        : (isDuplex
                                ? "手机与电脑双向实时音频互通 · 支持回声隔离"
                                : (isPull ? "将电脑声卡声音低延迟发送到手机播放" : "将手机媒体声音低延迟同步到电脑播放")));
                tvStatusDetail.setTextColor(getColor(!localCaptureHint.isEmpty() ? R.color.status_warn : R.color.text_muted));
                if (!localCaptureHint.isEmpty() && !hasRecordAudioPermission()) {
                    statusCard.setOnClickListener(v -> {
                        if (!shouldShowRequestPermissionRationale(Manifest.permission.RECORD_AUDIO)) {
                            openAppPermissionSettings();
                        } else {
                            requestCapturePermission();
                        }
                    });
                }
                waveVisualizer.updateLevels(false, null);
                break;
        }

        updateStateBadgeUi(streaming, isPull, isDuplex, captureNeeded, unisolated);

        GradientDrawable dotDrawable = new GradientDrawable();
        dotDrawable.setShape(GradientDrawable.OVAL);
        dotDrawable.setColor(dotColor);
        statusDot.setBackground(dotDrawable);

        if (showHalo) {
            GradientDrawable haloDrawable = new GradientDrawable();
            haloDrawable.setShape(GradientDrawable.OVAL);
            haloDrawable.setColor(Color.argb(46, Color.red(dotColor), Color.green(dotColor), Color.blue(dotColor)));
            statusDotHalo.setBackground(haloDrawable);
            statusDotHalo.setVisibility(View.VISIBLE);
        } else {
            statusDotHalo.setVisibility(View.INVISIBLE);
        }

        etHost.setEnabled(!active);
        etHost.setAlpha(active ? 0.55f : 1.0f);

        if (active) {
            btnAction.setBackgroundResource(R.drawable.bg_btn_danger);
            ivActionIcon.setImageResource(R.drawable.ic_stop);
            tvActionLabel.setText(R.string.btn_stop);
            tvActionLabel.setTextColor(getColor(R.color.status_danger));
        } else {
            btnAction.setBackgroundResource(R.drawable.bg_btn_primary);
            ivActionIcon.setImageResource(R.drawable.ic_play);
            tvActionLabel.setText(isDuplex
                    ? R.string.btn_start_duplex
                    : (isPull ? R.string.btn_start_pull : R.string.btn_start_push));
            tvActionLabel.setTextColor(getColor(R.color.text_on_primary));
        }

        String pcVer = StreamService.getPcAppVersion();
        if (streaming && pcVer != null && !pcVer.isEmpty()) {
            tvFooterInfo.setText("WaveBridge v" + appVersion + " · 电脑端 v" + pcVer + " · 局域网直连");
        } else {
            tvFooterInfo.setText("WaveBridge v" + appVersion + " · " + getString(R.string.footer_privacy));
        }
    }

    private void ensureTickerRunning() {
        if (!tickerRunning) {
            tickerRunning = true;
            uiHandler.removeCallbacks(uiTicker);
            uiHandler.post(uiTicker);
        }
    }

    private String resolvePcEndpointLabel(boolean active, String host) {
        if (active) {
            String peer = StreamService.getPcDeviceName();
            if (peer != null && !peer.isEmpty()) return peer;
            String disc = host != null ? discoveredDevices.get(host) : null;
            if (disc != null && !disc.isEmpty()) return disc;
            return (host != null && !host.isEmpty()) ? host : "电脑端";
        }
        String typed = etHost.getText().toString().trim();
        String disc = discoveredDevices.get(typed);
        if (disc != null && !disc.isEmpty()) return disc;
        return !typed.isEmpty() ? typed : "电脑端";
    }

    private void updateStateBadgeUi(boolean streaming, boolean isPull, boolean isDuplex,
                                    boolean captureNeeded, boolean unisolated) {
        String captureErr = StreamService.getCaptureError();
        if (captureNeeded) {
            if (captureErr != null && !captureErr.isEmpty()) {
                showStateBadge("捕获失败", R.drawable.bg_pill_danger, R.color.status_danger);
            } else {
                showStateBadge("待授权", R.drawable.bg_pill_warn, R.color.status_warn);
            }
        } else if (streaming && !isPull && StreamService.isPcMuted()) {
            showStateBadge("电脑已静音", R.drawable.bg_pill_warn, R.color.status_warn);
        } else if (unisolated) {
            showStateBadge("未隔离回声", R.drawable.bg_pill_warn, R.color.status_warn);
        } else if (streaming && isDuplex && StreamService.isPcEchoIsolated()) {
            showStateBadge("回声隔离", R.drawable.bg_pill_live, R.color.status_live);
        } else {
            tvStateBadge.setVisibility(View.GONE);
        }
    }

    private void showStateBadge(String text, int bgRes, int colorRes) {
        tvStateBadge.setText(text);
        tvStateBadge.setBackgroundResource(bgRes);
        tvStateBadge.setTextColor(getColor(colorRes));
        tvStateBadge.setVisibility(View.VISIBLE);
    }

    private void updateStreamingTelemetryLine() {
        if (StreamService.isCaptureNeeded()) return;
        String effMode = selectedMode;
        boolean isPull = StreamService.MODE_PC_TO_PHONE.equals(effMode);
        boolean isDuplex = StreamService.MODE_BIDIRECTIONAL.equals(effMode);

        double mbps = StreamService.getBitrateKbps() / 1000.0;
        int rate = StreamService.getActiveSampleRate();
        String rateLabel = String.format(Locale.US, "%.1f kHz", rate / 1000.0).replace(".0 ", " ");
        String chLabel = StreamService.getActiveChannels() == 1 ? "单声道" : "立体声";
        String mbpsLabel = String.format(Locale.US, "%.2f Mbps", mbps);
        String pcSource = StreamService.getPcCaptureName();
        int rxBuf = StreamService.getRxBufferMs();

        String detail;
        if (isPull) {
            String srcPart = (pcSource != null && !pcSource.isEmpty()) ? pcSource : StreamService.getCurrentHost();
            detail = rxBuf > 0
                    ? String.format(Locale.US, "%s · %s · 缓冲 %d ms · %s", rateLabel, mbpsLabel, rxBuf, srcPart)
                    : String.format(Locale.US, "%s · %s · %s", rateLabel, mbpsLabel, srcPart);
        } else if (isDuplex) {
            detail = rxBuf > 0
                    ? String.format(Locale.US, "%s · 双向 · %s · 缓冲 %d ms", rateLabel, mbpsLabel, rxBuf)
                    : String.format(Locale.US, "%s · 双向 · %s", rateLabel, mbpsLabel);
        } else {
            detail = String.format(Locale.US, "%s · %s · %s · %s", rateLabel, chLabel, mbpsLabel, StreamService.getCurrentHost());
        }
        tvStatusDetail.setText(detail);
        tvStatusDetail.setTextColor(getColor(R.color.text_secondary));
    }

    private void updatePcVolumeControlsUi(boolean streaming) {
        boolean isPull = StreamService.MODE_PC_TO_PHONE.equals(selectedMode);
        boolean controllable = streaming && !isPull;
        boolean muted = StreamService.isPcMuted();
        int volPct = StreamService.getPcVolumePct();

        rowPcVolume.setAlpha(controllable ? 1.0f : 0.48f);
        btnPcMute.setEnabled(controllable);
        seekPcVolume.setEnabled(controllable);

        btnPcMute.setImageResource(muted ? R.drawable.ic_mute : R.drawable.ic_volume);
        if (!draggingPcVolume) {
            syncingControlsFromService = true;
            seekPcVolume.setProgress(volPct);
            syncingControlsFromService = false;
            tvPcVolumePct.setText(muted ? "静音" : (volPct + "%"));
        }
        tvPcVolumePct.setTextColor(getColor(muted ? R.color.status_warn : R.color.text_secondary));

        if (isPull) {
            tvPcVolumeHint.setText(R.string.pc_volume_pull_hint);
            tvPcVolumeHint.setVisibility(View.VISIBLE);
        } else if (!streaming) {
            tvPcVolumeHint.setText(R.string.pc_volume_idle_hint);
            tvPcVolumeHint.setVisibility(View.VISIBLE);
        } else {
            tvPcVolumeHint.setVisibility(View.GONE);
        }
    }

    private void startSelectedMode() {
        String ip = etHost.getText().toString().trim();
        if (ip.isEmpty()) {
            showHostError("请输入电脑局域网 IP 或等待自动发现");
            etHost.requestFocus();
            return;
        }
        if (!isValidIpv4(ip)) {
            showHostError("IPv4 地址格式无效，例如 192.168.1.20");
            etHost.requestFocus();
            return;
        }
        tvHostError.setVisibility(View.GONE);
        saveHostAndRecent(ip);
        renderHostChips();
        discoverer.stop();

        if (StreamService.modeNeedsCapture(selectedMode)) {
            pendingStart = true;
            requestCapturePermission();
        } else {
            launchService(ip, 0, null);
        }
    }

    private void showHostError(String msg) {
        tvHostError.setText(msg);
        tvHostError.setVisibility(View.VISIBLE);
    }

    private static boolean isValidIpv4(String ip) {
        String[] parts = ip.split("\\.", -1);
        if (parts.length != 4) return false;
        for (String p : parts) {
            if (p.isEmpty() || p.length() > 3) return false;
            int val = 0;
            for (int i = 0; i < p.length(); i++) {
                char c = p.charAt(i);
                if (c < '0' || c > '9') return false;
                val = val * 10 + (c - '0');
            }
            if (val > 255) return false;
        }
        return true;
    }

    private void launchService(String ip, int resultCode, Intent projection) {
        Intent svc = new Intent(this, StreamService.class);
        svc.setAction(StreamService.ACTION_START);
        svc.putExtra("mode", selectedMode);
        svc.putExtra("host", ip);
        svc.putExtra("latencyPreset", selectedLatency);
        svc.putExtra("autoReconnect", swReconnect.isChecked());
        String hintName = discoveredDevices.get(ip);
        if (hintName != null && !hintName.isEmpty()) {
            svc.putExtra("pcHintName", hintName);
        }
        if (projection != null) {
            svc.putExtra("resultCode", resultCode);
            svc.putExtra("projection", projection);
        }
        startForegroundService(svc);
        applyStateUi(StreamService.State.CONNECTING, selectedMode, ip, "正在连接 " + ip + "…");
    }

    private void stopSync() {
        Intent stop = new Intent(this, StreamService.class);
        stop.setAction(StreamService.ACTION_STOP);
        startService(stop);
    }

    @Override
    public void onRequestPermissionsResult(int requestCode, String[] permissions, int[] grantResults) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode != RECORD_AUDIO_REQUEST) return;

        boolean granted = grantResults.length > 0 && grantResults[0] == PackageManager.PERMISSION_GRANTED;
        if (granted) {
            localCaptureHint = "";
            if (pendingCaptureAfterMicPerm) {
                pendingCaptureAfterMicPerm = false;
                launchScreenCaptureIntent();
            }
        } else {
            pendingCaptureAfterMicPerm = false;
            pendingStart = false;
            boolean permanentlyDenied = !shouldShowRequestPermissionRationale(Manifest.permission.RECORD_AUDIO);
            localCaptureHint = permanentlyDenied
                    ? "点此去系统设置开启「录音权限」（仅用于内录，不会开启麦克风）"
                    : "需要录音权限才能捕获手机媒体声音（不会开启麦克风）";
            refreshCurrentStateUi();
        }
    }

    @Override
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        super.onActivityResult(requestCode, resultCode, data);
        if (requestCode != CAPTURE_REQUEST) return;
        boolean granted = resultCode == RESULT_OK && data != null;

        if (pendingStart) {
            pendingStart = false;
            if (granted) {
                localCaptureHint = "";
                launchService(etHost.getText().toString().trim(), resultCode, data);
            } else {
                localCaptureHint = "已取消媒体捕获授权，请重试";
                refreshCurrentStateUi();
            }
            return;
        }
        if (granted && StreamService.isServiceActive()) {
            localCaptureHint = "";
            Intent svc = new Intent(this, StreamService.class);
            svc.setAction(StreamService.ACTION_PROJECTION);
            svc.putExtra("resultCode", resultCode);
            svc.putExtra("projection", data);
            startService(svc);
        }
    }

    private void saveHostAndRecent(String ip) {
        SharedPreferences prefs = getPreferences(MODE_PRIVATE);
        List<String> list = loadRecentHosts();
        list.remove(ip);
        list.add(0, ip);
        while (list.size() > 4) list.remove(list.size() - 1);

        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < list.size(); i++) {
            if (i > 0) sb.append(',');
            sb.append(list.get(i));
        }
        prefs.edit()
                .putString(PREF_HOST, ip)
                .putString(PREF_RECENTS, sb.toString())
                .apply();
    }

    private List<String> loadRecentHosts() {
        String raw = getPreferences(MODE_PRIVATE).getString(PREF_RECENTS, "");
        List<String> out = new ArrayList<>();
        if (raw != null && !raw.isEmpty()) {
            for (String part : raw.split(",")) {
                String t = part.trim();
                if (!t.isEmpty() && !out.contains(t)) out.add(t);
            }
        }
        return out;
    }

    private void renderHostChips() {
        Map<String, String> combined = new LinkedHashMap<>(discoveredDevices);
        for (String recent : loadRecentHosts()) {
            if (!combined.containsKey(recent)) {
                combined.put(recent, "");
            }
        }

        recentContainer.removeAllViews();
        if (combined.isEmpty()) {
            recentScroll.setVisibility(View.GONE);
            return;
        }
        recentScroll.setVisibility(View.VISIBLE);
        float d = getResources().getDisplayMetrics().density;
        String currentTyped = etHost.getText().toString().trim();

        for (Map.Entry<String, String> entry : combined.entrySet()) {
            String ip = entry.getKey();
            String name = entry.getValue();
            boolean isLiveLan = discoveredDevices.containsKey(ip);
            boolean isSelected = ip.equals(currentTyped);

            String label = (name != null && !name.isEmpty()) ? (name + " · " + ip) : ip;
            if (isLiveLan) label = "● " + label;

            TextView chip = new TextView(this);
            chip.setText(label);
            chip.setTextSize(TypedValue.COMPLEX_UNIT_SP, 11.5f);
            chip.setTypeface(Typeface.MONOSPACE);
            chip.setTextColor(getColor(isSelected
                    ? R.color.text_primary
                    : (isLiveLan ? R.color.status_live : R.color.text_secondary)));
            chip.setBackgroundResource(isSelected ? R.drawable.bg_chip_active : R.drawable.bg_chip);
            int ph = (int) (10 * d);
            int pv = (int) (5 * d);
            chip.setPadding(ph, pv, ph, pv);
            LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                    LinearLayout.LayoutParams.WRAP_CONTENT,
                    LinearLayout.LayoutParams.WRAP_CONTENT);
            lp.setMarginEnd((int) (8 * d));
            chip.setLayoutParams(lp);
            chip.setOnClickListener(v -> {
                if (!StreamService.isServiceActive()) {
                    v.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY);
                    manualHostMode = true;
                    discoverer.stop();
                    setHostTextProgrammatically(ip);
                    updateDiscoveryStateUi("已选择 · 重新搜索", R.drawable.bg_pill_neutral, R.color.text_primary);
                    renderHostChips();
                    refreshBridgePreview();
                }
            });
            recentContainer.addView(chip);
        }
    }

    private void updateBatteryStatusUi() {
        PowerManager pm = (PowerManager) getSystemService(POWER_SERVICE);
        boolean ignored = pm != null && pm.isIgnoringBatteryOptimizations(getPackageName());
        if (ignored) {
            tvBatteryStatus.setText(R.string.battery_ok);
            tvBatteryStatus.setBackgroundResource(R.drawable.bg_pill_live);
            tvBatteryStatus.setTextColor(getColor(R.color.status_live));
            ivBatteryChevron.setVisibility(View.GONE);
        } else {
            tvBatteryStatus.setText(R.string.battery_go);
            tvBatteryStatus.setBackground(null);
            tvBatteryStatus.setTextColor(getColor(R.color.text_secondary));
            ivBatteryChevron.setVisibility(View.VISIBLE);
        }
    }

    private void updateLocalIpHint() {
        String ip = detectLocalIpv4();
        if (ip != null) {
            tvLocalWifiIp.setText(ip);
            tvLocalWifiIp.setBackgroundResource(R.drawable.bg_pill_neutral);
            tvLocalWifiIp.setTextColor(getColor(R.color.text_muted));
            tvLocalWifiIp.setVisibility(View.VISIBLE);
        } else {
            tvLocalWifiIp.setText("未连 Wi‑Fi");
            tvLocalWifiIp.setBackgroundResource(R.drawable.bg_pill_warn);
            tvLocalWifiIp.setTextColor(getColor(R.color.status_warn));
            tvLocalWifiIp.setVisibility(View.VISIBLE);
        }
    }

    private static String detectLocalIpv4() {
        try {
            Enumeration<NetworkInterface> ifaces = NetworkInterface.getNetworkInterfaces();
            while (ifaces != null && ifaces.hasMoreElements()) {
                NetworkInterface ni = ifaces.nextElement();
                if (!ni.isUp() || ni.isLoopback()) continue;
                String name = ni.getName().toLowerCase(Locale.US);
                if (!name.startsWith("wlan") && !name.startsWith("eth") && !name.startsWith("ap")) continue;
                Enumeration<InetAddress> addrs = ni.getInetAddresses();
                while (addrs.hasMoreElements()) {
                    InetAddress a = addrs.nextElement();
                    if (a instanceof Inet4Address && !a.isLoopbackAddress()) {
                        return a.getHostAddress();
                    }
                }
            }
        } catch (Exception ignored) {}
        return null;
    }

    private void openBatterySettings() {
        try {
            Intent i = new Intent(Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS);
            i.setData(Uri.parse("package:" + getPackageName()));
            startActivity(i);
        } catch (Exception e) {
            try {
                startActivity(new Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS));
            } catch (Exception ignored) {}
        }
    }

    private static String formatDuration(long totalSeconds) {
        long h = totalSeconds / 3600;
        long m = (totalSeconds % 3600) / 60;
        long s = totalSeconds % 60;
        if (h > 0) return String.format(Locale.US, "%02d:%02d:%02d", h, m, s);
        return String.format(Locale.US, "%02d:%02d", m, s);
    }
}
