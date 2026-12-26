using System.Drawing.Drawing2D;
using WaveBridge.Controls;

namespace WaveBridge;

/// <summary>
/// Monochrome Carbon preferences dialog for desktop software behavior,
/// Windows startup, window pinning, and Start Menu / Desktop shortcuts.
/// </summary>
public sealed class SettingsForm : Form
{
    private readonly AppSettings _settings;
    private readonly Action _onSettingsChanged;

    private readonly ModernToggleSwitch _swAutoStart;
    private readonly ModernToggleSwitch _swAutostartMinimized;
    private readonly ModernToggleSwitch _swStartMinimized;
    private readonly ModernToggleSwitch _swMinimizeOnClose;
    private readonly ModernToggleSwitch _swAlwaysOnTop;
    private readonly ModernToggleSwitch _swStartMenuShortcut;
    private readonly ModernToggleSwitch _swDesktopShortcut;
    private readonly Label _lblFeedback;
    private bool _syncing;

    public SettingsForm(AppSettings settings, Action onSettingsChanged)
    {
        _settings = settings;
        _onSettingsChanged = onSettingsChanged;

        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw,
            true);

        Text = "WaveBridge 偏好设置";
        Icon = AppIcons.LoadAppIcon();
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.BgCanvas;
        ForeColor = Theme.TextPrimary;
        ShowInTaskbar = false;
        MaximizeBox = false;
        MinimizeBox = false;
        TopMost = settings.AlwaysOnTop;

        float dpi = DeviceDpi / 96f;
        int S(int v) => (int)Math.Round(v * dpi);

        ClientSize = new Size(S(404), S(518));

        var btnClose = new ModernButton
        {
            Tone = ButtonTone.DangerGhost,
            Glyph = GlyphKind.Close,
            CornerRadius = S(6),
            Bounds = new Rectangle(S(358), S(10), S(30), S(26))
        };
        btnClose.Click += (_, _) => Close();
        Controls.Add(btnClose);

        // ============================================================
        // Card 1: Startup & Window Behavior
        // ============================================================
        var cardStartup = new ModernCardPanel
        {
            Bounds = new Rectangle(S(18), S(50), S(368), S(264)),
            CornerRadius = S(14)
        };
        cardStartup.Paint += (_, e) => PaintRowDividers(e.Graphics, cardStartup.Width, S, [52, 104, 156, 208]);

        _swAutoStart = AddToggleRow(
            cardStartup, S, 0,
            "开机自动启动",
            "登录 Windows 时自动运行 WaveBridge",
            OnAutoStartToggled);

        _swAutostartMinimized = AddToggleRow(
            cardStartup, S, 52,
            "自启动时静默驻留托盘",
            "随系统启动后不弹出主窗口，直接在托盘待命",
            () =>
            {
                _settings.StartMinimizedOnAutostart = _swAutostartMinimized!.Checked;
                SaveAndNotify();
            });

        _swStartMinimized = AddToggleRow(
            cardStartup, S, 104,
            "每次启动时隐藏到托盘",
            "手动打开程序时也默认最小化至系统托盘",
            () =>
            {
                _settings.StartMinimized = _swStartMinimized!.Checked;
                SaveAndNotify();
            });

        _swMinimizeOnClose = AddToggleRow(
            cardStartup, S, 156,
            "关闭窗口时隐藏到托盘",
            "点击右上角 × 时保持后台运行，不直接退出",
            () =>
            {
                _settings.MinimizeToTrayOnClose = _swMinimizeOnClose!.Checked;
                SaveAndNotify();
            });

        _swAlwaysOnTop = AddToggleRow(
            cardStartup, S, 208,
            "主窗口置顶显示",
            "保持 WaveBridge 面板始终位于其他窗口之上",
            () =>
            {
                _settings.AlwaysOnTop = _swAlwaysOnTop!.Checked;
                TopMost = _settings.AlwaysOnTop;
                SaveAndNotify();
            });

        Controls.Add(cardStartup);

        // ============================================================
        // Card 2: Desktop Software Integration
        // ============================================================
        var cardIntegration = new ModernCardPanel
        {
            Bounds = new Rectangle(S(18), S(326), S(368), S(156)),
            CornerRadius = S(14)
        };
        cardIntegration.Paint += (_, e) => PaintRowDividers(e.Graphics, cardIntegration.Width, S, [52, 104]);

        _swStartMenuShortcut = AddToggleRow(
            cardIntegration, S, 0,
            "开始菜单快捷方式",
            "添加到开始菜单，支持系统搜索一键启动",
            OnStartMenuShortcutToggled);

        _swDesktopShortcut = AddToggleRow(
            cardIntegration, S, 52,
            "桌面快捷方式",
            "在桌面保留 WaveBridge 快速启动图标",
            OnDesktopShortcutToggled);

        // Row 3: Config directory button
        var lblDataTitle = new Label
        {
            Text = "配置与数据目录",
            Font = Theme.FontUi(8.8f, FontStyle.Regular),
            ForeColor = Theme.TextPrimary,
            BackColor = Color.Transparent,
            Bounds = new Rectangle(S(16), S(112), S(220), S(18)),
            TextAlign = ContentAlignment.MiddleLeft
        };
        var lblDataSub = new Label
        {
            Text = @"%LocalAppData%\WaveBridge",
            Font = Theme.FontMono(7.5f, FontStyle.Regular),
            ForeColor = Theme.TextMuted,
            BackColor = Color.Transparent,
            Bounds = new Rectangle(S(16), S(131), S(236), S(16)),
            TextAlign = ContentAlignment.MiddleLeft
        };
        var btnOpenFolder = new ModernButton
        {
            Text = "打开",
            Glyph = GlyphKind.Folder,
            Tone = ButtonTone.Secondary,
            CornerRadius = S(7),
            Font = Theme.FontUi(8.2f, FontStyle.Regular),
            Bounds = new Rectangle(S(280), S(116), S(72), S(28))
        };
        btnOpenFolder.Click += (_, _) => DesktopIntegration.OpenSettingsDirectory();
        cardIntegration.Controls.AddRange([lblDataTitle, lblDataSub, btnOpenFolder]);

        Controls.Add(cardIntegration);

        // ============================================================
        // Footer
        // ============================================================
        _lblFeedback = new Label
        {
            Text = $"WaveBridge {AppInfo.DisplayVersion} · 桌面端设置实时保存",
            Font = Theme.FontMono(7.6f, FontStyle.Regular),
            ForeColor = Theme.TextMuted,
            BackColor = Color.Transparent,
            Bounds = new Rectangle(S(20), S(488), S(270), S(22)),
            TextAlign = ContentAlignment.MiddleLeft
        };

        var btnRepo = new ModernButton
        {
            Text = "GitHub",
            Glyph = GlyphKind.ExternalLink,
            Tone = ButtonTone.Ghost,
            CornerRadius = S(6),
            Font = Theme.FontUi(8.0f, FontStyle.Regular),
            Bounds = new Rectangle(S(304), S(486), S(82), S(26))
        };
        btnRepo.Click += (_, _) => DesktopIntegration.OpenRepoUrl();

        Controls.AddRange([_lblFeedback, btnRepo]);

        SyncFromSystemAndSettings();
    }

    public void SyncFromSystemAndSettings()
    {
        _syncing = true;
        bool autoStart = DesktopIntegration.IsAutoStartEnabled();
        if (_settings.LaunchAtStartup != autoStart)
        {
            _settings.LaunchAtStartup = autoStart;
            _settings.Save();
        }
        _swAutoStart.SetCheckedSilently(autoStart);
        _swAutostartMinimized.SetCheckedSilently(_settings.StartMinimizedOnAutostart);
        _swAutostartMinimized.Enabled = autoStart;
        _swStartMinimized.SetCheckedSilently(_settings.StartMinimized);
        _swMinimizeOnClose.SetCheckedSilently(_settings.MinimizeToTrayOnClose);
        _swAlwaysOnTop.SetCheckedSilently(_settings.AlwaysOnTop);
        _swStartMenuShortcut.SetCheckedSilently(DesktopIntegration.HasStartMenuShortcut());
        _swDesktopShortcut.SetCheckedSilently(DesktopIntegration.HasDesktopShortcut());
        _syncing = false;
    }

    private void OnAutoStartToggled()
    {
        if (_syncing) return;
        bool desired = _swAutoStart.Checked;
        if (DesktopIntegration.SetAutoStartEnabled(desired))
        {
            _settings.LaunchAtStartup = desired;
            _swAutostartMinimized.Enabled = desired;
            SaveAndNotify();
            ShowFeedback(desired ? "已开启开机自动启动" : "已关闭开机自动启动", isError: false);
        }
        else
        {
            _syncing = true;
            _swAutoStart.SetCheckedSilently(!desired);
            _syncing = false;
            ShowFeedback("写入开机启动项失败，请检查安全软件拦截", isError: true);
        }
    }

    private void OnStartMenuShortcutToggled()
    {
        if (_syncing) return;
        bool desired = _swStartMenuShortcut.Checked;
        if (DesktopIntegration.SetStartMenuShortcut(desired))
        {
            ShowFeedback(desired ? "已添加开始菜单快捷方式" : "已移除开始菜单快捷方式", isError: false);
        }
        else
        {
            _syncing = true;
            _swStartMenuShortcut.SetCheckedSilently(!desired);
            _syncing = false;
            ShowFeedback("更新开始菜单快捷方式失败", isError: true);
        }
    }

    private void OnDesktopShortcutToggled()
    {
        if (_syncing) return;
        bool desired = _swDesktopShortcut.Checked;
        if (DesktopIntegration.SetDesktopShortcut(desired))
        {
            ShowFeedback(desired ? "已创建桌面快捷方式" : "已移除桌面快捷方式", isError: false);
        }
        else
        {
            _syncing = true;
            _swDesktopShortcut.SetCheckedSilently(!desired);
            _syncing = false;
            ShowFeedback("更新桌面快捷方式失败", isError: true);
        }
    }

    private void SaveAndNotify()
    {
        _settings.Save();
        _onSettingsChanged();
    }

    private void ShowFeedback(string text, bool isError)
    {
        _lblFeedback.Text = text;
        _lblFeedback.ForeColor = isError ? Theme.StatusDanger : Theme.StatusLive;
    }

    private ModernToggleSwitch AddToggleRow(
        ModernCardPanel card,
        Func<int, int> S,
        int topY,
        string title,
        string subtitle,
        Action onChanged)
    {
        var lblTitle = new Label
        {
            Text = title,
            Font = Theme.FontUi(8.8f, FontStyle.Regular),
            ForeColor = Theme.TextPrimary,
            BackColor = Color.Transparent,
            Bounds = new Rectangle(S(16), S(topY + 8), S(284), S(18)),
            TextAlign = ContentAlignment.MiddleLeft
        };
        var lblSub = new Label
        {
            Text = subtitle,
            Font = Theme.FontUi(7.6f, FontStyle.Regular),
            ForeColor = Theme.TextMuted,
            BackColor = Color.Transparent,
            Bounds = new Rectangle(S(16), S(topY + 27), S(284), S(16)),
            TextAlign = ContentAlignment.MiddleLeft
        };
        var toggle = new ModernToggleSwitch
        {
            Bounds = new Rectangle(S(310), S(topY + 14), S(42), S(24))
        };
        toggle.CheckedChanged += (_, _) =>
        {
            if (!_syncing) onChanged();
        };
        card.Controls.AddRange([lblTitle, lblSub, toggle]);
        return toggle;
    }

    private static void PaintRowDividers(Graphics g, int width, Func<int, int> S, int[] yPositions)
    {
        using var pen = new Pen(Theme.DividerLine, 1f);
        int x1 = S(16);
        int x2 = width - x1;
        foreach (int y in yPositions)
        {
            g.DrawLine(pen, x1, S(y), x2, S(y));
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            Close();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyModernWindowChrome(Handle);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && e.Y <= (int)(46 * (DeviceDpi / 96f)))
        {
            Theme.ReleaseCapture();
            Theme.SendMessage(Handle, Theme.WM_NCLBUTTONDOWN, Theme.HT_CAPTION, IntPtr.Zero);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(Theme.BgCanvas);

        float dpi = DeviceDpi / 96f;
        float S(float v) => v * dpi;

        using (var bgGrad = new LinearGradientBrush(
            new PointF(0, 0),
            new PointF(0, Height),
            Color.FromArgb(14, 18, 26),
            Theme.BgCanvas))
        {
            g.FillRectangle(bgGrad, ClientRectangle);
        }

        if (!Theme.IsWindows11OrGreater)
        {
            using var border = new Pen(Theme.BorderStrong, 1f);
            g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        }

        var iconRect = new RectangleF(S(18), S(16), S(16), S(16));
        ModernButton.DrawGlyph(g, GlyphKind.Settings, iconRect, Theme.AccentStart);

        using var titleFont = Theme.FontDisplay(10.5f, FontStyle.Bold);
        var titleRect = new Rectangle((int)S(40), (int)S(11), (int)S(180), (int)S(26));
        TextRenderer.DrawText(
            g,
            "偏好设置",
            titleFont,
            titleRect,
            Theme.TextPrimary,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}
