using WaveBridge.Controls;

namespace WaveBridge;

public sealed class TrayApp : ApplicationContext
{
    private const int MenuWidth = 256;
    private const int SubMenuWidth = 196;

    private readonly AppSettings _settings;
    private readonly AudioEngine _engine;
    private readonly MainForm _mainForm;
    private readonly LanDiscoveryService _discovery;
    private readonly NotifyIcon _tray;
    private readonly Icon _iconIdle;
    private readonly Icon _iconConnected;

    private readonly DarkContextMenuStrip _menu;
    private readonly ToolStripMenuItem _menuHeader;
    private readonly ToolStripMenuItem _menuIp;
    private readonly ToolStripMenuItem _menuShowHide;
    private readonly ToolStripMenuItem _menuMode;
    private readonly ToolStripMenuItem _menuModePush;
    private readonly ToolStripMenuItem _menuModePull;
    private readonly ToolStripMenuItem _menuModeDuplex;
    private readonly ToolStripMenuItem _menuLatency;
    private readonly ToolStripMenuItem _menuLatLow;
    private readonly ToolStripMenuItem _menuLatBalanced;
    private readonly ToolStripMenuItem _menuLatStable;
    private readonly ToolStripMenuItem _menuMute;
    private readonly ToolStripMenuItem _menuPlayPause;
    private readonly ToolStripMenuItem _menuPrev;
    private readonly ToolStripMenuItem _menuNext;
    private readonly ToolStripMenuItem _menuDisconnect;
    private readonly ToolStripMenuItem _menuAutoStart;
    private readonly ToolStripMenuItem _menuSettings;
    private readonly SynchronizationContext _ui;
    private readonly CancellationTokenSource _ipcCts = new();
    private bool _disposed;

    public TrayApp(EventWaitHandle? showSignal, bool launchedByAutostart = false, bool forceMinimized = false)
    {
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _settings = AppSettings.Load();
        DesktopIntegration.SyncAutoStartPathIfEnabled();

        _engine = new AudioEngine(_settings);
        _mainForm = new MainForm(_engine, _settings, ExitThread);
        _discovery = new LanDiscoveryService(
            getAdvertisedIp: () => _mainForm.CurrentAdvertisedIp ?? NetworkHelper.GetBestEndpoint(_settings.PreferredAdapter)?.IpAddress,
            isConnected: () => _engine.GetTelemetry().IsConnected);

        _iconIdle = AppIcons.CreateTrayIcon(connected: false);
        _iconConnected = AppIcons.CreateTrayIcon(connected: true);

        _menuHeader = DarkContextMenuStrip.CreateHeaderItem(
            "等待手机连接",
            $"TCP {AudioEngine.ListenPort}",
            Theme.StatusIdle,
            AppInfo.DisplayVersion,
            MenuWidth);

        _menuIp = DarkContextMenuStrip.CreateItem(
            "复制本机地址",
            GlyphKind.Copy,
            (_, _) => _mainForm.CopyCurrentIp(),
            rightHint: "检测中…",
            minWidth: MenuWidth);

        _menuShowHide = DarkContextMenuStrip.CreateItem(
            "打开主界面",
            GlyphKind.Window,
            (_, _) => ToggleMainWindow(),
            minWidth: MenuWidth);

        _menuModePush = DarkContextMenuStrip.CreateItem("手机 → 电脑", onClick: (_, _) => _engine.SetMode(TransferMode.PhoneToPc), minWidth: SubMenuWidth);
        _menuModePull = DarkContextMenuStrip.CreateItem("电脑 → 手机", onClick: (_, _) => _engine.SetMode(TransferMode.PcToPhone), minWidth: SubMenuWidth);
        _menuModeDuplex = DarkContextMenuStrip.CreateItem("双向同步", onClick: (_, _) => _engine.SetMode(TransferMode.Bidirectional), minWidth: SubMenuWidth);
        _menuMode = DarkContextMenuStrip.CreateItem("传输模式", GlyphKind.Swap, minWidth: MenuWidth);
        _menuMode.DropDownItems.AddRange([_menuModePush, _menuModePull, _menuModeDuplex]);

        _menuLatLow = DarkContextMenuStrip.CreateItem("低延迟", onClick: (_, _) => SetLatencyFromTray(LatencyPreset.Low), rightHint: "~90 ms", minWidth: SubMenuWidth);
        _menuLatBalanced = DarkContextMenuStrip.CreateItem("均衡", onClick: (_, _) => SetLatencyFromTray(LatencyPreset.Balanced), rightHint: "~180 ms", minWidth: SubMenuWidth);
        _menuLatStable = DarkContextMenuStrip.CreateItem("高稳定", onClick: (_, _) => SetLatencyFromTray(LatencyPreset.Stable), rightHint: "~450 ms", minWidth: SubMenuWidth);
        _menuLatency = DarkContextMenuStrip.CreateItem("延迟预设", GlyphKind.Bolt, minWidth: MenuWidth);
        _menuLatency.DropDownItems.AddRange([_menuLatLow, _menuLatBalanced, _menuLatStable]);

        _menuMute = DarkContextMenuStrip.CreateItem(
            "电脑播放静音",
            GlyphKind.Volume,
            (_, _) => _engine.ToggleMuteFromExternal(),
            minWidth: MenuWidth);

        _menuPlayPause = DarkContextMenuStrip.CreateItem(
            "播放 / 暂停",
            GlyphKind.Play,
            (_, _) => _engine.TogglePlayPause(),
            rightHint: "Space",
            minWidth: MenuWidth);
        _menuPlayPause.Enabled = false;

        _menuPrev = DarkContextMenuStrip.CreateItem(
            "上一集",
            GlyphKind.Prev,
            (_, _) => _engine.SendCommand(PlaybackCommand.Previous),
            minWidth: MenuWidth);
        _menuPrev.Enabled = false;

        _menuNext = DarkContextMenuStrip.CreateItem(
            "下一集",
            GlyphKind.Next,
            (_, _) => _engine.SendCommand(PlaybackCommand.Next),
            minWidth: MenuWidth);
        _menuNext.Enabled = false;

        _menuDisconnect = DarkContextMenuStrip.CreateItem(
            "断开当前连接",
            GlyphKind.Disconnect,
            (_, _) => _engine.DisconnectClient(),
            isDanger: true,
            minWidth: MenuWidth);
        _menuDisconnect.Visible = false;

        _menuAutoStart = DarkContextMenuStrip.CreateItem(
            "开机自动启动",
            GlyphKind.Rocket,
            (_, _) => ToggleAutoStartFromTray(),
            minWidth: MenuWidth);

        _menuSettings = DarkContextMenuStrip.CreateItem(
            "偏好设置…",
            GlyphKind.Settings,
            (_, _) => _mainForm.OpenSettings(),
            minWidth: MenuWidth);

        var menuExit = DarkContextMenuStrip.CreateItem(
            "退出 WaveBridge",
            GlyphKind.Power,
            (_, _) => ExitThread(),
            isDanger: true,
            minWidth: MenuWidth);

        _menu = new DarkContextMenuStrip();
        _menu.Opening += (_, _) => RefreshDynamicTrayItems();
        _menu.Items.AddRange([
            _menuHeader,
            _menuIp,
            DarkContextMenuStrip.CreateSeparator(),
            _menuShowHide,
            _menuMode,
            _menuLatency,
            _menuMute,
            DarkContextMenuStrip.CreateSeparator(),
            _menuPlayPause,
            _menuPrev,
            _menuNext,
            _menuDisconnect,
            DarkContextMenuStrip.CreateSeparator(),
            _menuAutoStart,
            _menuSettings,
            DarkContextMenuStrip.CreateSeparator(),
            menuExit
        ]);

        _tray = new NotifyIcon
        {
            Icon = _iconIdle,
            Visible = true,
            Text = $"WaveBridge {AppInfo.DisplayVersion} · 等待手机连接",
            ContextMenuStrip = _menu
        };

        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                ToggleMainWindow();
            }
            else if (e.Button == MouseButtons.Middle)
            {
                _engine.TogglePlayPause();
            }
        };

        _mainForm.EndpointsUpdated += UpdateTrayIpText;
        _mainForm.SettingsChanged += SyncAutoStartVisual;
        _engine.StateChanged += OnEngineStateChanged;

        UpdateTrayIpText();
        SyncAutoStartVisual();
        SyncMenuVisuals(_engine.GetTelemetry());
        _engine.Start();
        _discovery.Start();

        bool startHidden = forceMinimized
            || _settings.StartMinimized
            || (launchedByAutostart && _settings.StartMinimizedOnAutostart);
        if (!startHidden)
        {
            _mainForm.ShowAndFocus();
        }

        if (showSignal != null)
        {
            _ = Task.Run(() => WaitForShowSignalLoop(showSignal, _ipcCts.Token));
        }
    }

    private void ToggleMainWindow()
    {
        if (_mainForm.Visible && _mainForm.WindowState != FormWindowState.Minimized)
            _mainForm.HideToTray();
        else
            _mainForm.ShowAndFocus();
    }

    private void SetLatencyFromTray(LatencyPreset preset)
    {
        _engine.LatencyMode = preset;
        _settings.LatencyMode = preset;
        _settings.Save();
        SyncMenuVisuals(_engine.GetTelemetry());
    }

    private void ToggleAutoStartFromTray()
    {
        bool next = !DesktopIntegration.IsAutoStartEnabled();
        if (DesktopIntegration.SetAutoStartEnabled(next))
        {
            _settings.LaunchAtStartup = next;
            _settings.Save();
            _mainForm.ApplySettingsFromExternal();
        }
        SyncAutoStartVisual();
    }

    private void RefreshDynamicTrayItems()
    {
        bool visible = _mainForm.Visible && _mainForm.WindowState != FormWindowState.Minimized;
        _menuShowHide.Text = visible ? "隐藏主界面" : "打开主界面";
        SyncAutoStartVisual();
        SyncMenuVisuals(_engine.GetTelemetry());
    }

    private void SyncAutoStartVisual()
    {
        bool enabled = DesktopIntegration.IsAutoStartEnabled();
        _menuAutoStart.Checked = enabled;
        _menuAutoStart.Tag = new MenuItemMeta(
            Glyph: GlyphKind.Rocket,
            RightHint: enabled ? "已开启" : null);
    }

    private void WaitForShowSignalLoop(EventWaitHandle showSignal, CancellationToken ct)
    {
        var handles = new[] { showSignal, ct.WaitHandle };
        while (!ct.IsCancellationRequested)
        {
            int idx = WaitHandle.WaitAny(handles);
            if (idx == 0)
            {
                _ui.Post(_ =>
                {
                    if (!_disposed) _mainForm.ShowAndFocus();
                }, null);
            }
            else
            {
                break;
            }
        }
    }

    private void UpdateTrayIpText()
    {
        string ip = _mainForm.CurrentDisplayIp;
        _menuIp.Enabled = _mainForm.CurrentAdvertisedIp != null;
        _menuIp.Tag = new MenuItemMeta(
            Glyph: GlyphKind.Copy,
            RightHint: ip);
        SyncMenuVisuals(_engine.GetTelemetry());
    }

    private void OnEngineStateChanged()
    {
        _ui.Post(_ =>
        {
            if (_disposed) return;
            SyncMenuVisuals(_engine.GetTelemetry());
        }, null);
    }

    private void SyncMenuVisuals(AudioTelemetry t)
    {
        _tray.Icon = t.IsConnected ? _iconConnected : _iconIdle;

        string peerLabel = !string.IsNullOrWhiteSpace(t.PeerName) ? t.PeerName : t.ClientIp;
        string tooltip = t.IsConnected
            ? $"WaveBridge {AppInfo.DisplayVersion} · {t.StatusText} ({peerLabel})"
            : $"WaveBridge {AppInfo.DisplayVersion} · {t.StatusText}";
        _tray.Text = tooltip.Length > 127 ? tooltip[..127] : tooltip;

        bool capturePending = t.IsConnected && t.Mode != TransferMode.PcToPhone && !t.PhoneCaptureReady;
        bool unisolated = t.IsConnected && t.Mode == TransferMode.Bidirectional && t.PhoneCaptureReady && !t.EchoIsolated;
        Color dotColor = t.LastError != null && !t.IsListening
            ? Theme.StatusDanger
            : (capturePending || unisolated)
                ? Theme.StatusWarn
                : t.IsConnected
                    ? Theme.StatusLive
                    : Theme.StatusIdle;

        string subtitle = t.IsConnected
            ? (!string.IsNullOrWhiteSpace(t.PeerName) && !string.IsNullOrWhiteSpace(t.ClientIp)
                ? $"{t.PeerName} · {t.ClientIp}"
                : peerLabel)
            : $"本机 {_mainForm.CurrentDisplayIp}:{AudioEngine.ListenPort}";

        _menuHeader.Text = t.StatusText;
        _menuHeader.Tag = new MenuItemMeta(
            IsHeader: true,
            Subtitle: subtitle,
            StatusDotColor: dotColor,
            VersionPill: AppInfo.DisplayVersion);

        _menuModePush.Checked = t.Mode == TransferMode.PhoneToPc;
        _menuModePull.Checked = t.Mode == TransferMode.PcToPhone;
        _menuModeDuplex.Checked = t.Mode == TransferMode.Bidirectional;
        string modeShort = t.Mode switch
        {
            TransferMode.PcToPhone => "电脑 → 手机",
            TransferMode.Bidirectional => "双向",
            _ => "手机 → 电脑"
        };
        _menuMode.Tag = new MenuItemMeta(Glyph: GlyphKind.Swap, RightHint: modeShort);

        _menuLatLow.Checked = t.LatencyMode == LatencyPreset.Low;
        _menuLatBalanced.Checked = t.LatencyMode == LatencyPreset.Balanced;
        _menuLatStable.Checked = t.LatencyMode == LatencyPreset.Stable;
        string latShort = t.LatencyMode switch
        {
            LatencyPreset.Low => "低延迟",
            LatencyPreset.Stable => "高稳定",
            _ => "均衡"
        };
        _menuLatency.Tag = new MenuItemMeta(Glyph: GlyphKind.Bolt, RightHint: latShort);

        _menuMute.Checked = t.Muted;
        int volPct = (int)Math.Round(t.Volume * 100f);
        _menuMute.Tag = new MenuItemMeta(
            Glyph: t.Muted ? GlyphKind.Mute : GlyphKind.Volume,
            RightHint: t.Muted ? "已静音" : $"{volPct}%");

        bool canControlPhone = t.IsConnected && t.Mode != TransferMode.PcToPhone;
        _menuPrev.Enabled = canControlPhone;
        _menuPlayPause.Enabled = canControlPhone;
        _menuNext.Enabled = canControlPhone;
        _menuDisconnect.Visible = t.IsConnected;

        bool showPause = canControlPhone && t.IsPlaying;
        _menuPlayPause.Text = canControlPhone ? (showPause ? "暂停播放" : "开始播放") : "播放 / 暂停";
        _menuPlayPause.Tag = new MenuItemMeta(
            Glyph: showPause ? GlyphKind.Pause : GlyphKind.Play,
            RightHint: canControlPhone ? "Space" : null);

        _menu.Invalidate();
    }

    protected override void ExitThreadCore()
    {
        if (!_disposed)
        {
            _disposed = true;
            try { _ipcCts.Cancel(); } catch { }
            _engine.StateChanged -= OnEngineStateChanged;
            _mainForm.EndpointsUpdated -= UpdateTrayIpText;
            _mainForm.SettingsChanged -= SyncAutoStartVisual;
            _discovery.Dispose();
            _mainForm.ForceClose();
            _mainForm.Dispose();
            _engine.Dispose();
            _tray.Visible = false;
            _tray.Dispose();
            _menu.Dispose();
            _iconIdle.Dispose();
            _iconConnected.Dispose();
            _ipcCts.Dispose();
        }
        base.ExitThreadCore();
    }
}
