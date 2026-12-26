using System.Drawing.Drawing2D;
using WaveBridge.Controls;

namespace WaveBridge;

public sealed class MainForm : Form
{
    private readonly AudioEngine _engine;
    private readonly AppSettings _settings;
    private readonly Action _requestExit;

    private readonly System.Windows.Forms.Timer _uiTimer;
    private readonly System.Windows.Forms.Timer _copyResetTimer;
    private readonly float[] _spectrumScratch = new float[SpectrumAnalyzer.Bands];
    private readonly ToolTip _toolTip;

    private readonly StatusBadge _badgeVersion;
    private readonly ModernButton _btnSettings;
    private readonly ModernButton _btnMinimize;
    private readonly ModernButton _btnClose;
    private readonly SegmentedSwitch _segMode;
    private SettingsForm? _settingsForm;

    private readonly ModernCardPanel _heroCard;
    private readonly Label _lblStatus;
    private readonly StatusBadge _badgeState;
    private readonly Label _lblPeerBadge;
    private readonly ModernButton _btnDisconnect;
    private readonly BridgeFlowView _bridgeFlow;
    private readonly SpectrumVisualizer _spectrum;
    private readonly Label _lblHeroTelemetry;
    private readonly ModernButton _btnPrev;
    private readonly ModernButton _btnPlayPause;
    private readonly ModernButton _btnNext;
    private readonly Label _lblRouteBanner;

    private readonly ModernCardPanel _netCard;
    private readonly StatusBadge _badgeDiscovery;
    private readonly Label _lblIp;
    private readonly Label _lblPort;
    private readonly ModernButton _btnCopyIp;
    private readonly ModernDropdownButton _btnAdapter;
    private readonly ModernButton _btnRefreshNet;
    private List<NetworkEndpointInfo> _endpoints = [];
    private NetworkEndpointInfo? _selectedEndpoint;

    private readonly ModernCardPanel _audioCard;
    private readonly ModernButton _btnMute;
    private readonly ModernSlider _sliderVolume;
    private readonly Label _lblVolumePct;
    private readonly Label _lblDeviceTitle;
    private readonly ModernDropdownButton _btnDevice;
    private readonly SegmentedSwitch _segLatency;
    private readonly Label _lblLatencyHint;

    private readonly Label _lblFooterInfo;
    private readonly ModernButton _btnTrayToggle;

    private bool _isConnectedVisual;
    private bool _isWarningVisual;
    private bool _hasErrorVisual;
    private bool _forceExit;
    private bool _syncingFromEngine;
    private string? _lastStatusText;

    public event Action? EndpointsUpdated;
    public event Action? SettingsChanged;

    public string CurrentDisplayIp => _selectedEndpoint?.IpAddress ?? "未检测到局域网";
    public string? CurrentAdvertisedIp => _selectedEndpoint?.IpAddress;

    public MainForm(AudioEngine engine, AppSettings settings, Action requestExit)
    {
        _engine = engine;
        _settings = settings;
        _requestExit = requestExit;

        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw,
            true);

        Text = AppInfo.ProductName;
        Icon = AppIcons.LoadAppIcon();
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.BgCanvas;
        ForeColor = Theme.TextPrimary;
        MaximizeBox = false;
        MinimizeBox = true;
        ShowInTaskbar = true;
        TopMost = _settings.AlwaysOnTop;

        _toolTip = new ToolTip
        {
            InitialDelay = 450,
            ReshowDelay = 150,
            AutoPopDelay = 4000
        };

        _uiTimer = new System.Windows.Forms.Timer { Interval = 33 };
        _uiTimer.Tick += (_, _) => TickUi();

        _copyResetTimer = new System.Windows.Forms.Timer { Interval = 1800 };
        _copyResetTimer.Tick += (_, _) =>
        {
            _copyResetTimer.Stop();
            _btnCopyIp!.Text = "复制";
            _btnCopyIp.Glyph = GlyphKind.Copy;
        };

        float dpi = DeviceDpi / 96f;
        int S(int v) => (int)Math.Round(v * dpi);

        ClientSize = new Size(S(456), S(696));

        // ============================================================
        // Header: Brand + Version Pill + Window Controls
        // ============================================================
        _badgeVersion = new StatusBadge
        {
            Text = AppInfo.DisplayVersion,
            Tone = BadgeTone.Neutral,
            Font = Theme.FontMono(7.4f, FontStyle.Regular),
            Bounds = new Rectangle(S(152), S(16), S(48), S(20))
        };
        _badgeVersion.MouseDown += OnHeaderMouseDown;

        _btnSettings = new ModernButton
        {
            Tone = ButtonTone.Ghost,
            Glyph = GlyphKind.Settings,
            CornerRadius = S(7),
            Bounds = new Rectangle(S(338), S(12), S(30), S(28))
        };
        _btnSettings.Click += (_, _) => OpenSettings();
        _toolTip.SetToolTip(_btnSettings, "偏好设置 (开机自启动 / 托盘 / 快捷方式)");

        _btnMinimize = new ModernButton
        {
            Tone = ButtonTone.Ghost,
            Glyph = GlyphKind.Minimize,
            CornerRadius = S(7),
            Bounds = new Rectangle(S(372), S(12), S(30), S(28))
        };
        _btnMinimize.Click += (_, _) => HideToTray();
        _toolTip.SetToolTip(_btnMinimize, "隐藏到托盘 (Esc)");

        _btnClose = new ModernButton
        {
            Tone = ButtonTone.DangerGhost,
            Glyph = GlyphKind.Close,
            CornerRadius = S(7),
            Bounds = new Rectangle(S(406), S(12), S(30), S(28))
        };
        _btnClose.Click += (_, _) => HandleCloseAction();

        // Update badge position precisely after measuring title font
        using (var titleFont = Theme.FontDisplay(11.2f, FontStyle.Bold))
        {
            var titleSize = TextRenderer.MeasureText(AppInfo.ProductName, titleFont, new Size(S(200), S(28)), TextFormatFlags.NoPadding);
            _badgeVersion.Location = new Point(S(54) + titleSize.Width + S(8), S(16));
        }

        Controls.AddRange([_badgeVersion, _btnSettings, _btnMinimize, _btnClose]);

        // ============================================================
        // Top 3-Way Synchronized Transfer Mode Switch
        // ============================================================
        _segMode = new SegmentedSwitch
        {
            Items = ["手机 → 电脑", "电脑 → 手机", "双向"],
            SelectedIndex = (int)_settings.Mode,
            Font = Theme.FontUi(8.8f, FontStyle.Regular),
            Bounds = new Rectangle(S(18), S(54), S(420), S(36))
        };
        _segMode.SelectedIndexChanged += OnModeChanged;
        Controls.Add(_segMode);

        // ============================================================
        // Card 1: Synchronized Live Bridge Hero Stage
        // ============================================================
        _heroCard = new ModernCardPanel
        {
            Bounds = new Rectangle(S(18), S(102), S(420), S(242)),
            CornerRadius = S(14)
        };
        _heroCard.Paint += OnHeroCardPaint;

        _lblStatus = new Label
        {
            Text = "等待手机连接",
            Font = Theme.FontDisplay(10.8f, FontStyle.Bold),
            ForeColor = Theme.TextPrimary,
            BackColor = Color.Transparent,
            AutoSize = true,
            Location = new Point(S(34), S(14))
        };

        _badgeState = new StatusBadge
        {
            Text = "",
            Tone = BadgeTone.Live,
            Font = Theme.FontUi(7.4f, FontStyle.Regular),
            Bounds = new Rectangle(S(130), S(14), S(74), S(20)),
            Visible = false
        };

        _lblPeerBadge = new Label
        {
            Text = $"TCP {AudioEngine.ListenPort}",
            Font = Theme.FontMono(8.2f, FontStyle.Regular),
            ForeColor = Theme.TextMuted,
            BackColor = Color.Transparent,
            AutoSize = false,
            Bounds = new Rectangle(S(226), S(14), S(178), S(22)),
            TextAlign = ContentAlignment.MiddleRight
        };

        _btnDisconnect = new ModernButton
        {
            Tone = ButtonTone.DangerTint,
            Glyph = GlyphKind.Disconnect,
            CornerRadius = S(7),
            Bounds = new Rectangle(S(380), S(13), S(24), S(24)),
            Visible = false
        };
        _btnDisconnect.Click += (_, _) => _engine.DisconnectClient();
        _toolTip.SetToolTip(_btnDisconnect, "断开当前手机连接");

        _bridgeFlow = new BridgeFlowView
        {
            Bounds = new Rectangle(S(16), S(48), S(388), S(36))
        };

        _spectrum = new SpectrumVisualizer
        {
            Bounds = new Rectangle(S(16), S(94), S(388), S(66))
        };

        _lblHeroTelemetry = new Label
        {
            Text = ModeIdleHint(_settings.Mode),
            Font = Theme.FontMono(8.0f, FontStyle.Regular),
            ForeColor = Theme.TextMuted,
            BackColor = Color.Transparent,
            AutoSize = false,
            Bounds = new Rectangle(S(18), S(166), S(384), S(20)),
            TextAlign = ContentAlignment.MiddleLeft
        };

        int btnY = S(192);
        int btnH = S(38);
        _btnPrev = new ModernButton
        {
            Text = "上一集",
            Glyph = GlyphKind.Prev,
            Tone = ButtonTone.Secondary,
            CornerRadius = S(10),
            Font = Theme.FontUi(8.6f, FontStyle.Regular),
            Bounds = new Rectangle(S(16), btnY, S(110), btnH)
        };
        _btnPrev.Click += (_, _) => _engine.SendCommand(PlaybackCommand.Previous);

        _btnPlayPause = new ModernButton
        {
            Text = "播放 / 暂停",
            Glyph = GlyphKind.Play,
            Tone = ButtonTone.Secondary,
            CornerRadius = S(10),
            Font = Theme.FontUi(8.9f, FontStyle.Bold),
            Bounds = new Rectangle(S(134), btnY, S(152), btnH)
        };
        _btnPlayPause.Click += (_, _) => _engine.TogglePlayPause();
        _toolTip.SetToolTip(_btnPlayPause, "远程控制手机媒体播放 (Space)");

        _btnNext = new ModernButton
        {
            Text = "下一集",
            Glyph = GlyphKind.Next,
            Tone = ButtonTone.Secondary,
            CornerRadius = S(10),
            Font = Theme.FontUi(8.6f, FontStyle.Regular),
            Bounds = new Rectangle(S(294), btnY, S(110), btnH)
        };
        _btnNext.Click += (_, _) => _engine.SendCommand(PlaybackCommand.Next);

        _lblRouteBanner = new Label
        {
            Text = "电脑声音实时发送到手机 · 不受本机音量/静音影响",
            Font = Theme.FontUi(8.2f, FontStyle.Regular),
            ForeColor = Theme.TextSecondary,
            BackColor = Color.Transparent,
            AutoSize = false,
            Bounds = new Rectangle(S(16), btnY, S(388), btnH),
            TextAlign = ContentAlignment.MiddleCenter,
            Visible = false
        };
        _lblRouteBanner.Paint += OnRouteBannerPaint;

        _heroCard.Controls.AddRange([
            _lblStatus, _badgeState, _lblPeerBadge, _btnDisconnect,
            _bridgeFlow, _spectrum, _lblHeroTelemetry,
            _btnPrev, _btnPlayPause, _btnNext, _lblRouteBanner
        ]);
        Controls.Add(_heroCard);

        // ============================================================
        // Card 2: Network & Auto-Discovery Card
        // ============================================================
        _netCard = new ModernCardPanel
        {
            Bounds = new Rectangle(S(18), S(356), S(420), S(114)),
            CornerRadius = S(14)
        };

        var lblNetTitle = new Label
        {
            Text = "局域网连接",
            Font = Theme.FontUi(8.8f, FontStyle.Regular),
            ForeColor = Theme.TextSecondary,
            BackColor = Color.Transparent,
            AutoSize = true,
            Location = new Point(S(16), S(14))
        };

        _badgeDiscovery = new StatusBadge
        {
            Text = "广播发现中",
            Tone = BadgeTone.Neutral,
            ShowDot = true,
            Font = Theme.FontUi(7.4f, FontStyle.Regular),
            Bounds = new Rectangle(S(92), S(13), S(86), S(20))
        };

        _btnAdapter = new ModernDropdownButton
        {
            Text = "Wi‑Fi",
            Font = Theme.FontUi(8.1f, FontStyle.Regular),
            Bounds = new Rectangle(S(216), S(11), S(156), S(26))
        };
        _btnAdapter.Click += OnAdapterButtonClick;

        _btnRefreshNet = new ModernButton
        {
            Tone = ButtonTone.Ghost,
            Glyph = GlyphKind.Refresh,
            CornerRadius = S(7),
            Bounds = new Rectangle(S(378), S(11), S(26), S(26))
        };
        _btnRefreshNet.Click += (_, _) => RefreshNetworkEndpoints(preserveSelection: false);
        _toolTip.SetToolTip(_btnRefreshNet, "刷新局域网网卡列表");

        _lblIp = new Label
        {
            Text = "检测中…",
            Font = Theme.FontMono(16.0f, FontStyle.Bold),
            ForeColor = Theme.TextPrimary,
            BackColor = Color.Transparent,
            AutoSize = true,
            Location = new Point(S(15), S(44))
        };

        _lblPort = new Label
        {
            Text = $":{AudioEngine.ListenPort}",
            Font = Theme.FontMono(10.0f, FontStyle.Regular),
            ForeColor = Theme.TextMuted,
            BackColor = Color.Transparent,
            AutoSize = true,
            Location = new Point(S(198), S(51))
        };

        _btnCopyIp = new ModernButton
        {
            Text = "复制",
            Glyph = GlyphKind.Copy,
            Tone = ButtonTone.Secondary,
            CornerRadius = S(9),
            Font = Theme.FontUi(8.6f, FontStyle.Regular),
            Bounds = new Rectangle(S(324), S(44), S(80), S(32))
        };
        _btnCopyIp.Click += (_, _) => CopyCurrentIp();
        _toolTip.SetToolTip(_btnCopyIp, "复制本机局域网 IP (Ctrl+C)");

        var lblNetTip = new Label
        {
            Text = "局域网自动发现本机（支持跨网段）· UDP 38652 / TCP 38651",
            Font = Theme.FontUi(7.9f, FontStyle.Regular),
            ForeColor = Theme.TextMuted,
            BackColor = Color.Transparent,
            Bounds = new Rectangle(S(16), S(85), S(388), S(18)),
            TextAlign = ContentAlignment.MiddleLeft
        };

        _netCard.Controls.AddRange([lblNetTitle, _badgeDiscovery, _btnAdapter, _btnRefreshNet, _lblIp, _lblPort, _btnCopyIp, lblNetTip]);
        Controls.Add(_netCard);

        // ============================================================
        // Card 3: Synchronized Audio & Latency Controls Card
        // ============================================================
        _audioCard = new ModernCardPanel
        {
            Bounds = new Rectangle(S(18), S(482), S(420), S(174)),
            CornerRadius = S(14)
        };
        _audioCard.Paint += OnAudioCardPaint;

        var lblVol = new Label
        {
            Text = "电脑音量",
            Font = Theme.FontUi(8.6f, FontStyle.Regular),
            ForeColor = Theme.TextSecondary,
            BackColor = Color.Transparent,
            Bounds = new Rectangle(S(16), S(13), S(66), S(28)),
            TextAlign = ContentAlignment.MiddleLeft
        };

        _btnMute = new ModernButton
        {
            Tone = ButtonTone.Ghost,
            Glyph = _settings.Muted ? GlyphKind.Mute : GlyphKind.Volume,
            ActiveHighlight = _settings.Muted,
            CornerRadius = S(7),
            Bounds = new Rectangle(S(84), S(13), S(28), S(28))
        };
        _btnMute.Click += OnMuteToggle;
        _toolTip.SetToolTip(_btnMute, "静音 / 取消静音（与手机端同步）");

        _sliderVolume = new ModernSlider
        {
            Value = Math.Clamp(_settings.Volume, 0f, 1f),
            MutedVisual = _settings.Muted,
            Bounds = new Rectangle(S(116), S(13), S(234), S(28))
        };
        _sliderVolume.ValueChanged += OnVolumeChanged;
        _sliderVolume.ValueCommitted += OnVolumeCommitted;

        _lblVolumePct = new Label
        {
            Text = FormatVolumePct(),
            Font = Theme.FontMono(8.6f, FontStyle.Regular),
            ForeColor = Theme.TextSecondary,
            BackColor = Color.Transparent,
            Bounds = new Rectangle(S(352), S(13), S(52), S(28)),
            TextAlign = ContentAlignment.MiddleRight
        };

        _lblDeviceTitle = new Label
        {
            Text = DeviceRoleLabel(_settings.Mode),
            Font = Theme.FontUi(8.6f, FontStyle.Regular),
            ForeColor = Theme.TextSecondary,
            BackColor = Color.Transparent,
            Bounds = new Rectangle(S(16), S(58), S(68), S(32)),
            TextAlign = ContentAlignment.MiddleLeft
        };

        _btnDevice = new ModernDropdownButton
        {
            Text = AudioDeviceWatcher.GetDisplayName(_engine.DeviceId),
            Font = Theme.FontUi(8.6f, FontStyle.Regular),
            Bounds = new Rectangle(S(88), S(58), S(316), S(32))
        };
        _btnDevice.Click += OnDeviceButtonClick;

        var lblLat = new Label
        {
            Text = "延迟预设",
            Font = Theme.FontUi(8.6f, FontStyle.Regular),
            ForeColor = Theme.TextSecondary,
            BackColor = Color.Transparent,
            Bounds = new Rectangle(S(16), S(106), S(78), S(20)),
            TextAlign = ContentAlignment.MiddleLeft
        };

        _lblLatencyHint = new Label
        {
            Text = LatencyHintText(_settings.LatencyMode),
            Font = Theme.FontMono(7.9f, FontStyle.Regular),
            ForeColor = Theme.TextMuted,
            BackColor = Color.Transparent,
            Bounds = new Rectangle(S(110), S(106), S(294), S(20)),
            TextAlign = ContentAlignment.MiddleRight
        };

        _segLatency = new SegmentedSwitch
        {
            Items = ["低延迟", "均衡", "高稳定"],
            SelectedIndex = (int)_settings.LatencyMode,
            Font = Theme.FontUi(8.5f, FontStyle.Regular),
            Bounds = new Rectangle(S(16), S(128), S(388), S(34))
        };
        _segLatency.SelectedIndexChanged += OnLatencyChanged;

        _audioCard.Controls.AddRange([lblVol, _btnMute, _sliderVolume, _lblVolumePct, _lblDeviceTitle, _btnDevice, lblLat, _lblLatencyHint, _segLatency]);
        Controls.Add(_audioCard);

        // ============================================================
        // Footer
        // ============================================================
        _lblFooterInfo = new Label
        {
            Text = $"WaveBridge {AppInfo.DisplayVersion} · 局域网直连",
            Font = Theme.FontMono(7.8f, FontStyle.Regular),
            ForeColor = Theme.TextMuted,
            BackColor = Color.Transparent,
            Bounds = new Rectangle(S(20), S(665), S(286), S(24)),
            TextAlign = ContentAlignment.MiddleLeft
        };

        _btnTrayToggle = new ModernButton
        {
            Tone = ButtonTone.Ghost,
            ShowActiveDot = true,
            CornerRadius = S(7),
            Font = Theme.FontUi(7.9f, FontStyle.Regular),
            Bounds = new Rectangle(S(314), S(664), S(124), S(26))
        };
        UpdateTrayToggleVisual();
        _btnTrayToggle.Click += (_, _) =>
        {
            _settings.MinimizeToTrayOnClose = !_settings.MinimizeToTrayOnClose;
            _settings.Save();
            UpdateTrayToggleVisual();
            SettingsChanged?.Invoke();
        };

        Controls.Add(_lblFooterInfo);
        Controls.Add(_btnTrayToggle);

        _engine.StateChanged += OnEngineStateChanged;
        _engine.DevicesChanged += OnEngineDevicesChanged;

        RestoreSavedWindowLocation();
        RefreshNetworkEndpoints(preserveSelection: true);
        SyncStateFromEngine();
    }

    public void OpenSettings()
    {
        if (_settingsForm != null && !_settingsForm.IsDisposed)
        {
            _settingsForm.SyncFromSystemAndSettings();
            _settingsForm.Activate();
            _settingsForm.BringToFront();
            return;
        }

        _settingsForm = new SettingsForm(_settings, () =>
        {
            ApplySettingsFromExternal();
            SettingsChanged?.Invoke();
        });
        _settingsForm.FormClosed += (_, _) => _settingsForm = null;

        if (Visible && WindowState != FormWindowState.Minimized)
        {
            _settingsForm.StartPosition = FormStartPosition.CenterParent;
            _settingsForm.Show(this);
        }
        else
        {
            _settingsForm.StartPosition = FormStartPosition.CenterScreen;
            _settingsForm.Show();
            _settingsForm.Activate();
        }
    }

    public void ApplySettingsFromExternal()
    {
        TopMost = _settings.AlwaysOnTop;
        UpdateTrayToggleVisual();
        if (_settingsForm != null && !_settingsForm.IsDisposed)
        {
            _settingsForm.TopMost = _settings.AlwaysOnTop;
            _settingsForm.SyncFromSystemAndSettings();
        }
    }

    private void RestoreSavedWindowLocation()
    {
        if (!_settings.WindowX.HasValue || !_settings.WindowY.HasValue) return;
        var candidate = new Rectangle(_settings.WindowX.Value, _settings.WindowY.Value, Width, Height);
        bool visibleOnAnyScreen = Screen.AllScreens.Any(s =>
        {
            var area = Rectangle.Intersect(s.WorkingArea, candidate);
            return area.Width >= 120 && area.Height >= 80;
        });
        if (visibleOnAnyScreen)
        {
            StartPosition = FormStartPosition.Manual;
            Location = candidate.Location;
        }
    }

    private void SaveWindowLocation()
    {
        if (WindowState != FormWindowState.Normal) return;
        _settings.WindowX = Location.X;
        _settings.WindowY = Location.Y;
        _settings.Save();
    }

    public void ForceClose()
    {
        _forceExit = true;
        Close();
    }

    public void ShowAndFocus()
    {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
        UpdateTimerCadence();
    }

    public void HideToTray()
    {
        Hide();
        UpdateTimerCadence();
    }

    public void CopyCurrentIp()
    {
        if (_selectedEndpoint == null) return;
        try
        {
            Clipboard.SetText(_selectedEndpoint.IpAddress);
            _btnCopyIp.Text = "已复制";
            _btnCopyIp.Glyph = GlyphKind.Check;
            _copyResetTimer.Stop();
            _copyResetTimer.Start();
        }
        catch { }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            if (_settings.MinimizeToTrayOnClose) HideToTray();
            return true;
        }
        if (keyData == (Keys.Control | Keys.C))
        {
            CopyCurrentIp();
            return true;
        }
        if (keyData == Keys.Space && _btnPlayPause.Visible && _btnPlayPause.Enabled)
        {
            _engine.TogglePlayPause();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyModernWindowChrome(Handle);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        UpdateTimerCadence();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        UpdateTimerCadence();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_forceExit && _settings.MinimizeToTrayOnClose && e.CloseReason == CloseReason.UserClosing)
        {
            SaveWindowLocation();
            e.Cancel = true;
            HideToTray();
            return;
        }
        SaveWindowLocation();
        if (_settingsForm != null && !_settingsForm.IsDisposed)
        {
            _settingsForm.Close();
        }
        _uiTimer.Stop();
        _copyResetTimer.Stop();
        _toolTip.Dispose();
        _engine.StateChanged -= OnEngineStateChanged;
        _engine.DevicesChanged -= OnEngineDevicesChanged;
        base.OnFormClosing(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && e.Y <= (int)(46 * (DeviceDpi / 96f)))
        {
            BeginWindowDrag();
        }
    }

    private void OnHeaderMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) BeginWindowDrag();
    }

    private void BeginWindowDrag()
    {
        Theme.ReleaseCapture();
        Theme.SendMessage(Handle, Theme.WM_NCLBUTTONDOWN, Theme.HT_CAPTION, IntPtr.Zero);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        float dpi = DeviceDpi / 96f;
        float S(float v) => v * dpi;

        // Subtle vertical obsidian canvas gradient
        using (var bgGrad = new LinearGradientBrush(
            new PointF(0, 0),
            new PointF(0, Height),
            Color.FromArgb(14, 18, 26),
            Theme.BgCanvas))
        {
            g.FillRectangle(bgGrad, ClientRectangle);
        }

        // Whisper-soft atmospheric top glow for studio depth
        using (var glowPath = new GraphicsPath())
        {
            glowPath.AddEllipse(-Width * 0.25f, -S(90), Width * 1.5f, S(220));
            Color glowTint = _isConnectedVisual ? Theme.AccentStart : Color.FromArgb(99, 130, 196);
            using var pgb = new PathGradientBrush(glowPath)
            {
                CenterColor = Color.FromArgb(_isConnectedVisual ? 22 : 14, glowTint.R, glowTint.G, glowTint.B),
                SurroundColors = [Color.FromArgb(0, glowTint.R, glowTint.G, glowTint.B)]
            };
            g.FillPath(pgb, glowPath);
        }

        // Subtle footer hairline divider
        using (var footLine = new Pen(Theme.DividerLine, 1f))
            g.DrawLine(footLine, S(18), S(660), Width - S(18), S(660));

        // Crisp architectural outer frame (visible on Win10; blends into Win11 DWM border)
        if (!Theme.IsWindows11OrGreater)
        {
            using var border = new Pen(Theme.BorderStrong, 1f);
            g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        }

        // Vector brand mark + wordmark
        AppIcons.DrawLogoMark(g, new RectangleF(S(18), S(12), S(28), S(28)), includeBadge: true);

        using var titleFont = Theme.FontDisplay(11.2f, FontStyle.Bold);
        var titleRect = new Rectangle((int)S(54), (int)S(12), (int)S(112), (int)S(28));
        TextRenderer.DrawText(g, AppInfo.ProductName, titleFont, titleRect, Theme.TextPrimary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    private void OnHeroCardPaint(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float dpi = DeviceDpi / 96f;

        Color dotColor = _hasErrorVisual
            ? Theme.StatusDanger
            : _isWarningVisual
                ? Theme.StatusWarn
                : _isConnectedVisual
                    ? Theme.StatusLive
                    : Theme.StatusIdle;

        float cx = 22f * dpi;
        float cy = 24.5f * dpi;
        float r = 4.0f * dpi;

        if (_isConnectedVisual || _isWarningVisual)
        {
            float haloR = 8.0f * dpi;
            using var halo = new SolidBrush(Color.FromArgb(52, dotColor.R, dotColor.G, dotColor.B));
            g.FillEllipse(halo, cx - haloR, cy - haloR, haloR * 2f, haloR * 2f);
        }

        using var core = new SolidBrush(dotColor);
        g.FillEllipse(core, cx - r, cy - r, r * 2f, r * 2f);
    }

    private void OnRouteBannerPaint(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float dpi = DeviceDpi / 96f;
        var rect = new RectangleF(0.5f, 0.5f, _lblRouteBanner.Width - 1.5f, _lblRouteBanner.Height - 1.5f);
        using var bg = new SolidBrush(Theme.BgWell);
        Theme.FillRoundedRect(g, bg, rect, 10f * dpi);
        using var border = new Pen(Theme.BorderSubtle, 1f);
        Theme.DrawRoundedRect(g, border, rect, 10f * dpi);
        TextRenderer.DrawText(
            g,
            _lblRouteBanner.Text,
            _lblRouteBanner.Font,
            _lblRouteBanner.ClientRectangle,
            _lblRouteBanner.ForeColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }

    private void OnAudioCardPaint(object? sender, PaintEventArgs e)
    {
        float dpi = DeviceDpi / 96f;
        using var pen = new Pen(Theme.DividerLine, 1f);
        int x1 = (int)(16 * dpi);
        int x2 = _audioCard.Width - x1;
        e.Graphics.DrawLine(pen, x1, (int)(50 * dpi), x2, (int)(50 * dpi));
        e.Graphics.DrawLine(pen, x1, (int)(99 * dpi), x2, (int)(99 * dpi));
    }

    private void HandleCloseAction()
    {
        if (_settings.MinimizeToTrayOnClose) HideToTray();
        else _requestExit();
    }

    private void OnEngineStateChanged()
    {
        if (IsDisposed || !IsHandleCreated) return;
        BeginInvoke(SyncStateFromEngine);
    }

    private void OnEngineDevicesChanged()
    {
        if (IsDisposed || !IsHandleCreated) return;
        BeginInvoke(() => _btnDevice.Text = AudioDeviceWatcher.GetDisplayName(_engine.DeviceId));
    }

    private void SyncStateFromEngine()
    {
        var t = _engine.GetTelemetry();
        bool capturePending = t.IsConnected && t.Mode != TransferMode.PcToPhone && !t.PhoneCaptureReady;
        bool unisolatedWarning = t.IsConnected && t.Mode == TransferMode.Bidirectional && t.PhoneCaptureReady && !t.EchoIsolated;

        _isConnectedVisual = t.IsConnected;
        _isWarningVisual = capturePending || unisolatedWarning;
        _hasErrorVisual = t.LastError != null && !t.IsListening;

        _lblStatus.Text = t.StatusText;
        _lastStatusText = t.StatusText;
        _btnDisconnect.Visible = t.IsConnected;
        _lblDeviceTitle.Text = DeviceRoleLabel(t.Mode);

        // Mirror authoritative engine state (including remote changes sent by phone) without re-triggering sends.
        _syncingFromEngine = true;
        _segMode.SetSelectedIndexSilently((int)t.Mode);
        _segLatency.SetSelectedIndexSilently((int)t.LatencyMode);
        _sliderVolume.SetValueSilently(t.Volume);
        _sliderVolume.MutedVisual = t.Muted;
        _sliderVolume.Invalidate();
        _btnMute.Glyph = t.Muted ? GlyphKind.Mute : GlyphKind.Volume;
        _btnMute.ActiveHighlight = t.Muted;
        _btnMute.Invalidate();
        _lblVolumePct.Text = FormatVolumePct();
        _lblLatencyHint.Text = LatencyHintText(t.LatencyMode);
        _syncingFromEngine = false;

        // Position semantic state badge dynamically right next to status label
        float dpi = DeviceDpi / 96f;
        int S(int v) => (int)Math.Round(v * dpi);
        UpdateHeroStateBadge(t, capturePending, unisolatedWarning, dpi);

        // Update bridge flow diagram
        string phoneEndpoint = t.IsConnected
            ? (!string.IsNullOrWhiteSpace(t.PeerName) ? t.PeerName : t.ClientIp)
            : "手机端";
        string pcEndpoint = $"本机 · {AppInfo.MachineDisplayName}";
        _bridgeFlow.UpdateState(t.Mode, t.IsConnected, _isWarningVisual, phoneEndpoint, pcEndpoint);

        // Update discovery badge
        UpdateDiscoveryBadge(t.IsConnected);

        bool isPcToPhone = t.Mode == TransferMode.PcToPhone;
        bool canControlPhone = t.IsConnected && !isPcToPhone;
        _btnPrev.Visible = !isPcToPhone;
        _btnPlayPause.Visible = !isPcToPhone;
        _btnNext.Visible = !isPcToPhone;
        _lblRouteBanner.Visible = isPcToPhone;

        _btnPrev.Enabled = canControlPhone;
        _btnPlayPause.Enabled = canControlPhone;
        _btnNext.Enabled = canControlPhone;

        _lblPeerBadge.Bounds = t.IsConnected
            ? new Rectangle(S(194), S(14), S(178), S(22))
            : new Rectangle(S(226), S(14), S(178), S(22));

        if (isPcToPhone)
        {
            _lblRouteBanner.Text = t.IsConnected && !string.IsNullOrWhiteSpace(t.CaptureSource)
                ? $"正在发送声卡: {t.CaptureSource} · 不受本机静音影响"
                : "连接后将捕获下方所选声卡音频发送至手机";
            _lblRouteBanner.ForeColor = t.IsConnected ? Theme.TextPrimary : Theme.TextMuted;
            _lblRouteBanner.Invalidate();
        }
        else if (canControlPhone)
        {
            _btnPlayPause.Text = t.IsPlaying ? "暂停" : "播放";
            _btnPlayPause.Glyph = t.IsPlaying ? GlyphKind.Pause : GlyphKind.Play;
            _btnPlayPause.Tone = t.IsPlaying ? ButtonTone.AccentSoft : ButtonTone.Primary;
            _btnPlayPause.Invalidate();
        }
        else
        {
            _btnPlayPause.Text = "播放 / 暂停";
            _btnPlayPause.Glyph = GlyphKind.Play;
            _btnPlayPause.Tone = ButtonTone.Secondary;
            _btnPlayPause.Invalidate();
        }

        if (!t.IsConnected)
        {
            _lblPeerBadge.Text = $"TCP {AudioEngine.ListenPort}";
            _lblPeerBadge.ForeColor = Theme.TextMuted;
            _lblHeroTelemetry.Text = ModeIdleHint(t.Mode);
            _lblHeroTelemetry.ForeColor = Theme.TextMuted;
            _lblFooterInfo.Text = t.LastError != null && !t.IsListening
                ? $"监听异常: {t.LastError}"
                : $"WaveBridge {AppInfo.DisplayVersion} · 局域网直连";
            _lblFooterInfo.ForeColor = t.LastError != null && !t.IsListening ? Theme.StatusDanger : Theme.TextMuted;
        }
        else
        {
            _lblFooterInfo.Text = string.IsNullOrWhiteSpace(t.PeerVersion)
                ? $"WaveBridge {AppInfo.DisplayVersion} · 已与手机同步"
                : $"WaveBridge {AppInfo.DisplayVersion} · 手机端 v{t.PeerVersion}";
            _lblFooterInfo.ForeColor = Theme.TextMuted;
        }

        _heroCard.Emphasized = t.IsConnected;
        _heroCard.AmbientGlowColor = _hasErrorVisual
            ? Theme.StatusDanger
            : _isWarningVisual
                ? Theme.StatusWarn
                : t.IsConnected
                    ? Theme.AccentStart
                    : null;
        _heroCard.Invalidate();
        Invalidate();
        UpdateTimerCadence();
    }

    private void UpdateHeroStateBadge(AudioTelemetry t, bool capturePending, bool unisolatedWarning, float dpi)
    {
        int x = _lblStatus.Left + _lblStatus.PreferredWidth + (int)(8 * dpi);
        int y = (int)(13 * dpi);
        int h = (int)(20 * dpi);

        if (capturePending)
        {
            _badgeState.Text = "待授权";
            _badgeState.Tone = BadgeTone.Warn;
            _badgeState.Bounds = new Rectangle(x, y, (int)(52 * dpi), h);
            _badgeState.Visible = true;
        }
        else if (t.IsConnected && t.Muted && t.Mode != TransferMode.PcToPhone)
        {
            _badgeState.Text = "已静音";
            _badgeState.Tone = BadgeTone.Warn;
            _badgeState.Bounds = new Rectangle(x, y, (int)(52 * dpi), h);
            _badgeState.Visible = true;
        }
        else if (unisolatedWarning)
        {
            _badgeState.Text = "未隔离回声";
            _badgeState.Tone = BadgeTone.Warn;
            _badgeState.Bounds = new Rectangle(x, y, (int)(74 * dpi), h);
            _badgeState.Visible = true;
        }
        else if (t.IsConnected && t.Mode == TransferMode.Bidirectional && t.EchoIsolated)
        {
            _badgeState.Text = "回声隔离";
            _badgeState.Tone = BadgeTone.Live;
            _badgeState.Bounds = new Rectangle(x, y, (int)(64 * dpi), h);
            _badgeState.Visible = true;
        }
        else
        {
            _badgeState.Visible = false;
        }
    }

    private void UpdateDiscoveryBadge(bool connected)
    {
        if (connected)
        {
            _badgeDiscovery.Text = "已配对";
            _badgeDiscovery.Tone = BadgeTone.Live;
        }
        else if (_selectedEndpoint == null)
        {
            _badgeDiscovery.Text = "无局域网";
            _badgeDiscovery.Tone = BadgeTone.Danger;
        }
        else
        {
            _badgeDiscovery.Text = "广播发现中";
            _badgeDiscovery.Tone = BadgeTone.Neutral;
        }
    }

    private void UpdateTimerCadence()
    {
        if (_uiTimer == null || _spectrum == null) return;
        bool visible = Visible && WindowState != FormWindowState.Minimized;
        if (!visible || !_isConnectedVisual)
        {
            _uiTimer.Stop();
            _spectrum.UpdateFrame(false, ReadOnlySpan<float>.Empty);
            return;
        }

        _uiTimer.Interval = 33;
        if (!_uiTimer.Enabled) _uiTimer.Start();
    }

    private void TickUi()
    {
        var t = _engine.GetTelemetry();
        _engine.CopySpectrumLevels(_spectrumScratch);
        _spectrum.UpdateFrame(t.IsConnected, _spectrumScratch);
        _bridgeFlow.AdvanceAnimation(0.036f);

        if (t.IsConnected)
        {
            string dur = t.SessionDuration.TotalHours >= 1
                ? t.SessionDuration.ToString(@"hh\:mm\:ss")
                : t.SessionDuration.ToString(@"mm\:ss");
            _lblPeerBadge.Text = $"{t.ClientIp} · {dur}";
            _lblPeerBadge.ForeColor = Theme.TextSecondary;

            string mbps = (t.BitrateKbps / 1000.0).ToString("0.00");
            string ch = t.RxChannels == 1 ? "单声道" : "立体声";
            string rx = t.PhoneCaptureReady
                ? $"{t.RxSampleRate / 1000.0:0.#} kHz · {ch} · 缓冲 {t.BufferMs} ms"
                : "请在手机端授权媒体音频捕获";
            _lblHeroTelemetry.Text = t.Mode switch
            {
                TransferMode.PcToPhone => $"48 kHz · 立体声 · {mbps} Mbps · 电脑回环",
                TransferMode.Bidirectional => t.PhoneCaptureReady
                    ? $"{t.RxSampleRate / 1000.0:0.#} kHz · 双向 · {mbps} Mbps · 缓冲 {t.BufferMs} ms"
                    : $"双向 · 请在手机端授权捕获 · {mbps} Mbps",
                _ => t.PhoneCaptureReady ? $"{rx} · {mbps} Mbps" : rx
            };
            _lblHeroTelemetry.ForeColor = t.PhoneCaptureReady || t.Mode == TransferMode.PcToPhone
                ? Theme.TextSecondary
                : Theme.StatusWarn;

            if (_lastStatusText != t.StatusText)
            {
                _lastStatusText = t.StatusText;
                _lblStatus.Text = t.StatusText;
            }
        }
    }

    public void RefreshNetworkEndpoints(bool preserveSelection)
    {
        _endpoints = NetworkHelper.GetCandidateEndpoints();
        if (_endpoints.Count == 0)
        {
            _selectedEndpoint = null;
            _lblIp.Text = "未连接局域网";
            _btnAdapter.Text = "无可用网卡";
            _btnCopyIp.Enabled = false;
        }
        else
        {
            string? pref = preserveSelection
                ? (_selectedEndpoint?.AdapterName ?? _settings.PreferredAdapter)
                : null;
            _selectedEndpoint = !string.IsNullOrWhiteSpace(pref)
                ? (_endpoints.FirstOrDefault(x => string.Equals(x.AdapterName, pref, StringComparison.OrdinalIgnoreCase)) ?? _endpoints[0])
                : _endpoints[0];

            _lblIp.Text = _selectedEndpoint.IpAddress;
            _btnAdapter.Text = $"{_selectedEndpoint.KindLabel} · {_selectedEndpoint.AdapterName}";
            _btnCopyIp.Enabled = true;
        }

        float dpi = DeviceDpi / 96f;
        _lblPort.Location = new Point(_lblIp.Left + _lblIp.PreferredWidth - (int)(1 * dpi), _lblIp.Top + (int)(8 * dpi));
        UpdateDiscoveryBadge(_isConnectedVisual);
        EndpointsUpdated?.Invoke();
    }

    private void OnAdapterButtonClick(object? sender, EventArgs e)
    {
        RefreshNetworkEndpoints(preserveSelection: true);
        if (_endpoints.Count == 0) return;

        var menu = CreateDarkMenu();
        foreach (var ep in _endpoints)
        {
            var item = DarkContextMenuStrip.CreateItem(
                $"{ep.KindLabel} · {ep.AdapterName}",
                rightHint: ep.IpAddress,
                minWidth: 268);
            item.Checked = _selectedEndpoint != null && ep.IpAddress == _selectedEndpoint.IpAddress && ep.AdapterName == _selectedEndpoint.AdapterName;
            var captured = ep;
            item.Click += (_, _) =>
            {
                _selectedEndpoint = captured;
                _settings.PreferredAdapter = captured.AdapterName;
                _settings.Save();
                _lblIp.Text = captured.IpAddress;
                _btnAdapter.Text = $"{captured.KindLabel} · {captured.AdapterName}";
                float dpi = DeviceDpi / 96f;
                _lblPort.Location = new Point(_lblIp.Left + _lblIp.PreferredWidth - (int)(1 * dpi), _lblIp.Top + (int)(8 * dpi));
                EndpointsUpdated?.Invoke();
            };
            menu.Items.Add(item);
        }
        menu.Show(_btnAdapter, new Point(0, _btnAdapter.Height + 4));
    }

    private void OnDeviceButtonClick(object? sender, EventArgs e)
    {
        var devices = AudioDeviceWatcher.GetRenderDevices();
        var menu = CreateDarkMenu();
        foreach (var dev in devices)
        {
            var item = DarkContextMenuStrip.CreateItem(dev.Name, minWidth: 296);
            item.Checked = dev.Id == _engine.DeviceId;
            var captured = dev;
            item.Click += (_, _) =>
            {
                _engine.SetDevice(captured.Id);
                _btnDevice.Text = captured.Name;
                _settings.AudioDeviceId = captured.Id ?? string.Empty;
                _settings.Save();
            };
            menu.Items.Add(item);
        }
        menu.Show(_btnDevice, new Point(0, _btnDevice.Height + 4));
    }

    private void OnMuteToggle(object? sender, EventArgs e)
    {
        if (_syncingFromEngine) return;
        bool next = !_engine.Muted;
        _engine.Muted = next;
        _settings.Muted = next;
        _settings.Save();

        _btnMute.Glyph = next ? GlyphKind.Mute : GlyphKind.Volume;
        _btnMute.ActiveHighlight = next;
        _btnMute.Invalidate();
        _sliderVolume.MutedVisual = next;
        _sliderVolume.Invalidate();
        _lblVolumePct.Text = FormatVolumePct();
        SyncStateFromEngine();
    }

    private void OnVolumeChanged(object? sender, EventArgs e)
    {
        if (_syncingFromEngine) return;
        float vol = _sliderVolume.Value;
        if (_engine.Muted && vol > 0.01f)
        {
            _engine.Muted = false;
            _settings.Muted = false;
            _btnMute.Glyph = GlyphKind.Volume;
            _btnMute.ActiveHighlight = false;
            _btnMute.Invalidate();
            _sliderVolume.MutedVisual = false;
        }
        _engine.Volume = vol;
        _settings.Volume = vol;
        _lblVolumePct.Text = FormatVolumePct();
    }

    private void OnVolumeCommitted(object? sender, EventArgs e)
    {
        if (_syncingFromEngine) return;
        _settings.Save();
        _engine.NotifyConfigToPeer();
    }

    private void OnModeChanged(object? sender, EventArgs e)
    {
        if (_syncingFromEngine) return;
        _engine.SetMode((TransferMode)_segMode.SelectedIndex);
    }

    private void OnLatencyChanged(object? sender, EventArgs e)
    {
        if (_syncingFromEngine) return;
        var mode = (LatencyPreset)_segLatency.SelectedIndex;
        _engine.LatencyMode = mode;
        _settings.LatencyMode = mode;
        _settings.Save();
        _lblLatencyHint.Text = LatencyHintText(mode);
    }

    private static string DeviceRoleLabel(TransferMode mode) => mode switch
    {
        TransferMode.PcToPhone => "捕获声卡",
        TransferMode.Bidirectional => "音频声卡",
        _ => "播放声卡"
    };

    private static string ModeIdleHint(TransferMode mode) => mode switch
    {
        TransferMode.PcToPhone => "将电脑声卡声音低延迟发送到手机播放",
        TransferMode.Bidirectional => "手机与电脑双向实时音频互通 · 支持回声隔离",
        _ => "将手机媒体声音低延迟同步到电脑播放"
    };

    private string FormatVolumePct() =>
        _engine.Muted ? "静音" : $"{(int)Math.Round(_sliderVolume.Value * 100f)}%";

    private static string LatencyHintText(LatencyPreset mode) => mode switch
    {
        LatencyPreset.Low => "~90 ms · 双端同步",
        LatencyPreset.Stable => "~450 ms · 双端同步",
        _ => "~180 ms · 双端同步"
    };

    private void UpdateTrayToggleVisual()
    {
        _btnTrayToggle.Text = _settings.MinimizeToTrayOnClose ? "关闭隐藏托盘" : "关闭直接退出";
        _btnTrayToggle.ActiveHighlight = _settings.MinimizeToTrayOnClose;
        _btnTrayToggle.Invalidate();
        _toolTip.SetToolTip(_btnClose, _settings.MinimizeToTrayOnClose ? "隐藏到系统托盘" : "退出 WaveBridge");
    }

    private static DarkContextMenuStrip CreateDarkMenu() => new();
}
