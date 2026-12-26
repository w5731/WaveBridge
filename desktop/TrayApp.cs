using WaveBridge.Controls;

namespace WaveBridge;

public sealed class TrayApp : ApplicationContext
{
    private readonly AppSettings _settings;
    private readonly AudioEngine _engine;
    private readonly MainForm _mainForm;
    private readonly LanDiscoveryService _discovery;
    private readonly NotifyIcon _tray;
    private readonly Icon _iconIdle;
    private readonly Icon _iconConnected;

    private readonly ToolStripMenuItem _menuStatus;
    private readonly ToolStripMenuItem _menuIp;
    private readonly ToolStripMenuItem _menuModePush;
    private readonly ToolStripMenuItem _menuModePull;
    private readonly ToolStripMenuItem _menuModeDuplex;
    private readonly ToolStripMenuItem _menuMute;
    private readonly ToolStripMenuItem _menuPlayPause;
    private readonly ToolStripMenuItem _menuPrev;
    private readonly ToolStripMenuItem _menuNext;
    private readonly SynchronizationContext _ui;
    private readonly CancellationTokenSource _ipcCts = new();
    private bool _disposed;

    public TrayApp(EventWaitHandle? showSignal)
    {
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _settings = AppSettings.Load();
        _engine = new AudioEngine(_settings);
        _mainForm = new MainForm(_engine, _settings, ExitThread);
        _discovery = new LanDiscoveryService(
            getAdvertisedIp: () => _mainForm.CurrentAdvertisedIp ?? NetworkHelper.GetBestEndpoint(_settings.PreferredAdapter)?.IpAddress,
            isConnected: () => _engine.GetTelemetry().IsConnected);

        _iconIdle = AppIcons.CreateTrayIcon(connected: false);
        _iconConnected = AppIcons.CreateTrayIcon(connected: true);

        _menuStatus = new ToolStripMenuItem($"WaveBridge {AppInfo.DisplayVersion} · 等待手机连接") { Enabled = false };
        _menuIp = new ToolStripMenuItem("本机地址: 检测中…", null, (_, _) => _mainForm.CopyCurrentIp());

        _menuModePush = new ToolStripMenuItem("手机 → 电脑", null, (_, _) => _engine.SetMode(TransferMode.PhoneToPc));
        _menuModePull = new ToolStripMenuItem("电脑 → 手机", null, (_, _) => _engine.SetMode(TransferMode.PcToPhone));
        _menuModeDuplex = new ToolStripMenuItem("双向同步", null, (_, _) => _engine.SetMode(TransferMode.Bidirectional));
        var modeSubmenu = new ToolStripMenuItem("传输模式");
        modeSubmenu.DropDownItems.AddRange([_menuModePush, _menuModePull, _menuModeDuplex]);

        _menuMute = new ToolStripMenuItem("电脑播放静音", null, (_, _) => _engine.ToggleMuteFromExternal());

        _menuPrev = new ToolStripMenuItem("上一集", null, (_, _) => _engine.SendCommand(PlaybackCommand.Previous)) { Enabled = false };
        _menuPlayPause = new ToolStripMenuItem("播放 / 暂停", null, (_, _) => _engine.TogglePlayPause()) { Enabled = false };
        _menuNext = new ToolStripMenuItem("下一集", null, (_, _) => _engine.SendCommand(PlaybackCommand.Next)) { Enabled = false };

        var menu = new ContextMenuStrip
        {
            Renderer = new DarkToolStripRenderer(),
            BackColor = Theme.BgCard,
            ForeColor = Theme.TextPrimary,
            Font = Theme.FontUi(9f, FontStyle.Regular)
        };
        menu.Items.Add(_menuStatus);
        menu.Items.Add(_menuIp);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("打开主界面", null, (_, _) => _mainForm.ShowAndFocus());
        menu.Items.Add(modeSubmenu);
        menu.Items.Add(_menuMute);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_menuPrev);
        menu.Items.Add(_menuPlayPause);
        menu.Items.Add(_menuNext);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出 WaveBridge", null, (_, _) => ExitThread());

        _tray = new NotifyIcon
        {
            Icon = _iconIdle,
            Visible = true,
            Text = $"WaveBridge {AppInfo.DisplayVersion} · 等待手机连接",
            ContextMenuStrip = menu
        };

        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                if (_mainForm.Visible && _mainForm.WindowState != FormWindowState.Minimized)
                    _mainForm.HideToTray();
                else
                    _mainForm.ShowAndFocus();
            }
            else if (e.Button == MouseButtons.Middle)
            {
                _engine.TogglePlayPause();
            }
        };

        _mainForm.EndpointsUpdated += UpdateTrayIpText;
        _engine.StateChanged += OnEngineStateChanged;

        UpdateTrayIpText();
        SyncMenuVisuals(_engine.GetTelemetry());
        _engine.Start();
        _discovery.Start();

        if (!_settings.StartMinimized)
        {
            _mainForm.ShowAndFocus();
        }

        if (showSignal != null)
        {
            _ = Task.Run(() => WaitForShowSignalLoop(showSignal, _ipcCts.Token));
        }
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
        _menuIp.Text = $"本机地址: {_mainForm.CurrentDisplayIp}  (点击复制)";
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

        _menuStatus.Text = t.IsConnected
            ? $"{t.StatusText} · {peerLabel}"
            : $"WaveBridge {AppInfo.DisplayVersion} · {t.StatusText}";

        _menuModePush.Checked = t.Mode == TransferMode.PhoneToPc;
        _menuModePull.Checked = t.Mode == TransferMode.PcToPhone;
        _menuModeDuplex.Checked = t.Mode == TransferMode.Bidirectional;
        _menuMute.Checked = t.Muted;

        bool canControlPhone = t.IsConnected && t.Mode != TransferMode.PcToPhone;
        _menuPrev.Enabled = canControlPhone;
        _menuPlayPause.Enabled = canControlPhone;
        _menuNext.Enabled = canControlPhone;
        _menuPlayPause.Text = t.IsConnected && t.IsPlaying ? "暂停播放" : "播放 / 暂停";
    }

    protected override void ExitThreadCore()
    {
        if (!_disposed)
        {
            _disposed = true;
            try { _ipcCts.Cancel(); } catch { }
            _engine.StateChanged -= OnEngineStateChanged;
            _discovery.Dispose();
            _mainForm.ForceClose();
            _mainForm.Dispose();
            _engine.Dispose();
            _tray.Visible = false;
            _tray.Dispose();
            _iconIdle.Dispose();
            _iconConnected.Dispose();
            _ipcCts.Dispose();
        }
        base.ExitThreadCore();
    }
}
