using System.Drawing.Drawing2D;

namespace WaveBridge.Controls;

public enum ButtonTone
{
    Primary,
    Secondary,
    Ghost,
    DangerGhost,
    DangerTint
}

public enum GlyphKind
{
    None,
    Prev,
    Play,
    Pause,
    Next,
    Copy,
    Check,
    Refresh,
    Volume,
    Mute,
    Disconnect,
    Minimize,
    Close,
    ChevronDown,
    ChevronRight,
    Phone,
    Laptop,
    Settings,
    Power,
    Window,
    Swap,
    Bolt,
    Folder,
    Rocket,
    ExternalLink
}

public enum BadgeTone
{
    Neutral,
    Live,
    Warn,
    Danger
}

public sealed class ModernCardPanel : Panel
{
    public int CornerRadius { get; set; } = 12;
    public Color FillColor { get; set; } = Theme.BgCard;
    public Color BorderColor { get; set; } = Theme.BorderSubtle;

    public ModernCardPanel()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw,
            true);
        BackColor = Theme.BgCanvas;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.BgCanvas);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var fill = new SolidBrush(FillColor);
        Theme.FillRoundedRect(g, fill, rect, CornerRadius);

        using var pen = new Pen(BorderColor, 1f);
        Theme.DrawRoundedRect(g, pen, rect, CornerRadius);

        base.OnPaint(e);
    }
}

public sealed class StatusBadge : Control
{
    private BadgeTone _tone = BadgeTone.Neutral;
    private bool _showDot;

    public BadgeTone Tone
    {
        get => _tone;
        set { if (_tone != value) { _tone = value; Invalidate(); } }
    }

    public bool ShowDot
    {
        get => _showDot;
        set { if (_showDot != value) { _showDot = value; Invalidate(); } }
    }

    public StatusBadge()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw,
            true);
        Font = Theme.FontMono(7.6f, FontStyle.Regular);
        BackColor = Theme.BgCard;
    }

    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

    private Color ResolveSurfaceBackColor() =>
        Parent is ModernCardPanel card ? card.FillColor : (Parent?.BackColor ?? Theme.BgCanvas);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(ResolveSurfaceBackColor());

        float dpi = DeviceDpi / 96f;
        (Color bg, Color fg, Color border, Color dot) = _tone switch
        {
            BadgeTone.Live => (Theme.StatusLiveBg, Theme.StatusLive, Color.FromArgb(64, 34, 197, 94), Theme.StatusLive),
            BadgeTone.Warn => (Theme.StatusWarnBg, Theme.StatusWarn, Color.FromArgb(72, 234, 179, 8), Theme.StatusWarn),
            BadgeTone.Danger => (Theme.StatusDangerBg, Theme.StatusDanger, Color.FromArgb(72, 239, 68, 68), Theme.StatusDanger),
            _ => (Theme.BgControl, Theme.TextSecondary, Theme.BorderSubtle, Theme.StatusIdle)
        };

        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        float radius = Height / 2f;
        using (var b = new SolidBrush(bg)) Theme.FillRoundedRect(g, b, rect, radius);
        using (var p = new Pen(border, 1f)) Theme.DrawRoundedRect(g, p, rect, radius);

        int leftPad = (int)(8 * dpi);
        if (_showDot)
        {
            float dr = 2.6f * dpi;
            float cx = leftPad + dr;
            float cy = Height / 2f;
            using var db = new SolidBrush(dot);
            g.FillEllipse(db, cx - dr, cy - dr, dr * 2f, dr * 2f);
            leftPad = (int)(cx + dr + 5 * dpi);
            var textRect = new Rectangle(leftPad, 0, Math.Max(4, Width - leftPad - (int)(6 * dpi)), Height);
            TextRenderer.DrawText(g, Text, Font, textRect, fg, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
        else
        {
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
    }
}

/// <summary>
/// Synchronized visual bridge strip matching Android's BridgeFlowView:
/// [Phone endpoint] ----(animated directional pulses)----> [PC endpoint].
/// </summary>
public sealed class BridgeFlowView : Control
{
    private TransferMode _mode = TransferMode.PhoneToPc;
    private bool _connected;
    private bool _warning;
    private string _phoneLabel = "手机端";
    private string _pcLabel = "本机";
    private float _phase;

    public BridgeFlowView()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw,
            true);
        BackColor = Theme.BgCard;
        Font = Theme.FontUi(8.2f, FontStyle.Regular);
    }

    public void UpdateState(TransferMode mode, bool connected, bool warning, string phoneLabel, string pcLabel)
    {
        bool changed = _mode != mode || _connected != connected || _warning != warning
            || !string.Equals(_phoneLabel, phoneLabel, StringComparison.Ordinal)
            || !string.Equals(_pcLabel, pcLabel, StringComparison.Ordinal);
        _mode = mode;
        _connected = connected;
        _warning = warning;
        _phoneLabel = string.IsNullOrWhiteSpace(phoneLabel) ? "手机端" : phoneLabel;
        _pcLabel = string.IsNullOrWhiteSpace(pcLabel) ? "本机" : pcLabel;
        if (changed) Invalidate();
    }

    public void AdvanceAnimation(float delta = 0.045f)
    {
        if (!_connected) return;
        _phase = (_phase + delta) % 1f;
        Invalidate();
    }

    private Color ResolveSurfaceBackColor() =>
        Parent is ModernCardPanel card ? card.FillColor : (Parent?.BackColor ?? Theme.BgCard);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(ResolveSurfaceBackColor());

        float dpi = DeviceDpi / 96f;
        var outer = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var bg = new SolidBrush(Theme.BgWell))
            Theme.FillRoundedRect(g, bg, outer, 8f * dpi);
        using (var border = new Pen(Theme.DividerLine, 1f))
            Theme.DrawRoundedRect(g, border, outer, 8f * dpi);

        float pad = 5f * dpi;
        float pillH = Height - pad * 2f;
        float pillW = Math.Clamp((Width - pad * 2f) * 0.36f, 108f * dpi, 134f * dpi);

        var phoneRect = new RectangleF(pad, pad, pillW, pillH);
        var pcRect = new RectangleF(Width - pad - pillW, pad, pillW, pillH);

        bool phoneActive = _connected && (_mode != TransferMode.PcToPhone || _connected);
        DrawEndpointPill(g, phoneRect, GlyphKind.Phone, _phoneLabel, active: phoneActive, highlightSource: _connected && _mode != TransferMode.PcToPhone, dpi);
        DrawEndpointPill(g, pcRect, GlyphKind.Laptop, _pcLabel, active: true, highlightSource: _connected && _mode != TransferMode.PhoneToPc, dpi);

        float trackX1 = phoneRect.Right + 8f * dpi;
        float trackX2 = pcRect.Left - 8f * dpi;
        if (trackX2 - trackX1 > 16f * dpi)
        {
            DrawBridgeTrack(g, trackX1, trackX2, Height / 2f, dpi);
        }
    }

    private void DrawEndpointPill(Graphics g, RectangleF rect, GlyphKind icon, string label, bool active, bool highlightSource, float dpi)
    {
        Color fillColor = active ? Theme.BgControl : Color.FromArgb(18, 18, 21);
        Color borderColor = highlightSource ? Theme.BorderStrong : Theme.BorderSubtle;
        Color fgColor = active ? Theme.TextPrimary : Theme.TextMuted;

        using (var bg = new SolidBrush(fillColor))
            Theme.FillRoundedRect(g, bg, rect, 6f * dpi);
        using (var pen = new Pen(borderColor, 1f))
            Theme.DrawRoundedRect(g, pen, rect, 6f * dpi);

        float iconSz = 12f * dpi;
        float iconX = rect.X + 8f * dpi;
        float iconY = rect.Y + (rect.Height - iconSz) / 2f;
        ModernButton.DrawGlyph(g, icon, new RectangleF(iconX, iconY, iconSz, iconSz), highlightSource ? Theme.TextPrimary : Theme.TextSecondary);

        int textX = (int)(iconX + iconSz + 5f * dpi);
        int textW = Math.Max(10, (int)(rect.Right - textX - 6f * dpi));
        var textRect = new Rectangle(textX, (int)rect.Y, textW, (int)rect.Height);
        TextRenderer.DrawText(g, label, Font, textRect, fgColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
    }

    private void DrawBridgeTrack(Graphics g, float x1, float x2, float cy, float dpi)
    {
        Color accent = !_connected
            ? Theme.TextMuted
            : _warning
                ? Theme.StatusWarn
                : Theme.StatusLive;

        Color railColor = _connected
            ? Color.FromArgb(70, accent.R, accent.G, accent.B)
            : Color.FromArgb(52, 52, 60);

        if (_mode == TransferMode.Bidirectional)
        {
            float dy = 5.5f * dpi;
            DrawSingleLane(g, x1, x2, cy - dy, forward: true, railColor, accent, dpi);
            DrawSingleLane(g, x1, x2, cy + dy, forward: false, railColor, accent, dpi);
        }
        else
        {
            DrawSingleLane(g, x1, x2, cy, forward: _mode == TransferMode.PhoneToPc, railColor, accent, dpi);
        }
    }

    private void DrawSingleLane(Graphics g, float x1, float x2, float y, bool forward, Color railColor, Color accent, float dpi)
    {
        using var railPen = new Pen(railColor, 1.35f * dpi) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        if (!_connected) railPen.DashStyle = DashStyle.Dot;
        g.DrawLine(railPen, x1, y, x2, y);

        // Direction arrowhead
        float arrowSz = 3.6f * dpi;
        using var arrowPen = new Pen(_connected ? accent : Theme.TextSecondary, 1.45f * dpi)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };
        if (forward)
        {
            g.DrawLines(arrowPen, [
                new PointF(x2 - arrowSz, y - arrowSz),
                new PointF(x2, y),
                new PointF(x2 - arrowSz, y + arrowSz)
            ]);
        }
        else
        {
            g.DrawLines(arrowPen, [
                new PointF(x1 + arrowSz, y - arrowSz),
                new PointF(x1, y),
                new PointF(x1 + arrowSz, y + arrowSz)
            ]);
        }

        if (_connected)
        {
            // Animated flowing signal pulses
            float span = Math.Max(4f, x2 - x1 - 4f * dpi);
            for (int k = 0; k < 2; k++)
            {
                float p = (_phase + k * 0.5f) % 1f;
                float t = forward ? p : (1f - p);
                float px = x1 + 2f * dpi + span * t;
                float alphaScale = MathF.Sin(p * MathF.PI); // fade cleanly in and out at ends
                int alpha = Math.Clamp((int)(235 * alphaScale), 20, 235);
                float r = 2.1f * dpi;
                using var dotBrush = new SolidBrush(Color.FromArgb(alpha, accent.R, accent.G, accent.B));
                g.FillEllipse(dotBrush, px - r, y - r, r * 2f, r * 2f);
            }
        }
    }
}

public sealed class ModernButton : Control
{
    private bool _hovered;
    private bool _pressed;

    public ButtonTone Tone { get; set; } = ButtonTone.Secondary;
    public GlyphKind Glyph { get; set; } = GlyphKind.None;
    public int CornerRadius { get; set; } = 8;
    public bool ActiveHighlight { get; set; }
    public bool ShowActiveDot { get; set; }

    public ModernButton()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw |
            ControlStyles.SupportsTransparentBackColor,
            true);
        Cursor = Cursors.Hand;
        Font = Theme.FontUi(9.2f, FontStyle.Regular);
        BackColor = Color.Transparent;
        TabStop = true;
    }

    protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hovered = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Enter or Keys.Space)
        {
            OnClick(EventArgs.Empty);
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        float dpi = DeviceDpi / 96f;
        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        (Color bg, Color fg, Color? border) = ResolveColors();

        if (bg.A > 0)
        {
            using var brush = new SolidBrush(bg);
            Theme.FillRoundedRect(g, brush, rect, CornerRadius);
        }

        if (border.HasValue)
        {
            using var pen = new Pen(border.Value, 1f);
            Theme.DrawRoundedRect(g, pen, rect, CornerRadius);
        }

        bool hasText = !string.IsNullOrEmpty(Text);
        bool hasGlyph = Glyph != GlyphKind.None;
        float glyphSize = Math.Min(Height * 0.42f, 15f * dpi);

        if (hasGlyph && !hasText)
        {
            var gRect = new RectangleF((Width - glyphSize) / 2f, (Height - glyphSize) / 2f, glyphSize, glyphSize);
            DrawGlyph(g, Glyph, gRect, fg);
        }
        else if (hasGlyph && hasText)
        {
            var textSize = TextRenderer.MeasureText(Text, Font, new Size(Width, Height), TextFormatFlags.NoPadding);
            float gap = 6f * dpi;
            float totalW = glyphSize + gap + textSize.Width;
            float startX = (Width - totalW) / 2f;
            var gRect = new RectangleF(startX, (Height - glyphSize) / 2f, glyphSize, glyphSize);
            DrawGlyph(g, Glyph, gRect, fg);

            var tRect = new Rectangle((int)(startX + glyphSize + gap), 0, (int)Math.Ceiling(textSize.Width + 4f), Height);
            TextRenderer.DrawText(g, Text, Font, tRect, fg, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding);
        }
        else if (hasText && ShowActiveDot)
        {
            var textSize = TextRenderer.MeasureText(Text, Font, new Size(Width, Height), TextFormatFlags.NoPadding);
            float dotD = 5.5f * dpi;
            float gap = 6f * dpi;
            float totalW = dotD + gap + textSize.Width;
            float startX = (Width - totalW) / 2f;
            using var db = new SolidBrush(ActiveHighlight ? Theme.StatusLive : Theme.StatusIdle);
            g.FillEllipse(db, startX, (Height - dotD) / 2f, dotD, dotD);

            var tRect = new Rectangle((int)(startX + dotD + gap), 0, (int)Math.Ceiling(textSize.Width + 4f), Height);
            TextRenderer.DrawText(g, Text, Font, tRect, fg, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding);
        }
        else if (hasText)
        {
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    private (Color Bg, Color Fg, Color? Border) ResolveColors()
    {
        if (!Enabled)
        {
            return Tone is ButtonTone.Ghost or ButtonTone.DangerGhost
                ? (Color.Transparent, Color.FromArgb(63, 63, 70), null)
                : (Color.FromArgb(20, 20, 23), Color.FromArgb(72, 72, 80), Color.FromArgb(30, 30, 34));
        }

        return Tone switch
        {
            ButtonTone.Primary => (
                _pressed ? Color.FromArgb(212, 212, 216) : _hovered ? Theme.AccentPrimaryHover : Theme.AccentPrimary,
                Theme.TextOnPrimary,
                null),
            ButtonTone.DangerTint => (
                _pressed ? Color.FromArgb(58, 24, 27) : _hovered ? Color.FromArgb(48, 21, 24) : Theme.StatusDangerBg,
                Theme.StatusDanger,
                Color.FromArgb(80, 239, 68, 68)),
            ButtonTone.DangerGhost => (
                _pressed ? Color.FromArgb(78, 24, 28) : _hovered ? Color.FromArgb(54, 20, 24) : Color.Transparent,
                _hovered ? Theme.StatusDanger : Theme.TextSecondary,
                null),
            ButtonTone.Ghost => (
                _pressed ? Theme.BgControlPress : _hovered ? Theme.BgControlHover : Color.Transparent,
                ActiveHighlight ? Theme.TextPrimary : _hovered ? Theme.TextPrimary : Theme.TextSecondary,
                null),
            _ => (
                _pressed ? Theme.BgControlPress : _hovered ? Theme.BgControlHover : Theme.BgControl,
                Theme.TextPrimary,
                _hovered ? Theme.BorderStrong : Theme.BorderSubtle)
        };
    }

    public static void DrawGlyph(Graphics g, GlyphKind kind, RectangleF r, Color color)
    {
        float stroke = Math.Clamp(r.Width * 0.115f, 1.3f, 2.0f);
        using var pen = new Pen(color, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var brush = new SolidBrush(color);

        float cx = r.X + r.Width / 2f;
        float cy = r.Y + r.Height / 2f;
        float w = r.Width;
        float h = r.Height;

        switch (kind)
        {
            case GlyphKind.Play:
            {
                PointF[] tri =
                [
                    new(r.X + w * 0.24f, r.Y + h * 0.14f),
                    new(r.X + w * 0.86f, cy),
                    new(r.X + w * 0.24f, r.Y + h * 0.86f)
                ];
                g.FillPolygon(brush, tri);
                break;
            }
            case GlyphKind.Pause:
            {
                float bw = w * 0.23f;
                float bh = h * 0.72f;
                float y = r.Y + h * 0.14f;
                Theme.FillRoundedRect(g, brush, new RectangleF(r.X + w * 0.18f, y, bw, bh), bw / 2f);
                Theme.FillRoundedRect(g, brush, new RectangleF(r.X + w * 0.59f, y, bw, bh), bw / 2f);
                break;
            }
            case GlyphKind.Next:
            {
                PointF[] tri =
                [
                    new(r.X + w * 0.14f, r.Y + h * 0.18f),
                    new(r.X + w * 0.66f, cy),
                    new(r.X + w * 0.14f, r.Y + h * 0.82f)
                ];
                g.FillPolygon(brush, tri);
                Theme.FillRoundedRect(g, brush, new RectangleF(r.X + w * 0.74f, r.Y + h * 0.18f, w * 0.14f, h * 0.64f), 1.5f);
                break;
            }
            case GlyphKind.Prev:
            {
                Theme.FillRoundedRect(g, brush, new RectangleF(r.X + w * 0.12f, r.Y + h * 0.18f, w * 0.14f, h * 0.64f), 1.5f);
                PointF[] tri =
                [
                    new(r.X + w * 0.86f, r.Y + h * 0.18f),
                    new(r.X + w * 0.34f, cy),
                    new(r.X + w * 0.86f, r.Y + h * 0.82f)
                ];
                g.FillPolygon(brush, tri);
                break;
            }
            case GlyphKind.Copy:
            {
                Theme.DrawRoundedRect(g, pen, new RectangleF(r.X + w * 0.34f, r.Y + h * 0.28f, w * 0.52f, h * 0.58f), 2f);
                g.DrawLine(pen, r.X + w * 0.16f, r.Y + h * 0.66f, r.X + w * 0.16f, r.Y + h * 0.16f);
                g.DrawLine(pen, r.X + w * 0.16f, r.Y + h * 0.16f, r.X + w * 0.64f, r.Y + h * 0.16f);
                break;
            }
            case GlyphKind.Check:
            {
                g.DrawLines(pen, [
                    new PointF(r.X + w * 0.16f, cy + h * 0.04f),
                    new PointF(r.X + w * 0.40f, r.Y + h * 0.76f),
                    new PointF(r.X + w * 0.86f, r.Y + h * 0.24f)
                ]);
                break;
            }
            case GlyphKind.Refresh:
            {
                var arc = RectangleF.Inflate(r, -w * 0.14f, -h * 0.14f);
                g.DrawArc(pen, arc, -30f, 290f);
                g.DrawLines(pen, [
                    new PointF(r.X + w * 0.66f, r.Y + h * 0.12f),
                    new PointF(r.X + w * 0.84f, r.Y + h * 0.28f),
                    new PointF(r.X + w * 0.62f, r.Y + h * 0.36f)
                ]);
                break;
            }
            case GlyphKind.Volume:
            {
                PointF[] cone =
                [
                    new(r.X + w * 0.12f, r.Y + h * 0.36f),
                    new(r.X + w * 0.32f, r.Y + h * 0.36f),
                    new(r.X + w * 0.54f, r.Y + h * 0.18f),
                    new(r.X + w * 0.54f, r.Y + h * 0.82f),
                    new(r.X + w * 0.32f, r.Y + h * 0.64f),
                    new(r.X + w * 0.12f, r.Y + h * 0.64f)
                ];
                g.FillPolygon(brush, cone);
                g.DrawArc(pen, r.X + w * 0.46f, r.Y + h * 0.26f, w * 0.30f, h * 0.48f, -50, 100);
                g.DrawArc(pen, r.X + w * 0.54f, r.Y + h * 0.14f, w * 0.38f, h * 0.72f, -52, 104);
                break;
            }
            case GlyphKind.Mute:
            {
                PointF[] cone =
                [
                    new(r.X + w * 0.12f, r.Y + h * 0.36f),
                    new(r.X + w * 0.32f, r.Y + h * 0.36f),
                    new(r.X + w * 0.54f, r.Y + h * 0.18f),
                    new(r.X + w * 0.54f, r.Y + h * 0.82f),
                    new(r.X + w * 0.32f, r.Y + h * 0.64f),
                    new(r.X + w * 0.12f, r.Y + h * 0.64f)
                ];
                g.FillPolygon(brush, cone);
                g.DrawLine(pen, r.X + w * 0.66f, r.Y + h * 0.34f, r.X + w * 0.90f, r.Y + h * 0.66f);
                g.DrawLine(pen, r.X + w * 0.90f, r.Y + h * 0.34f, r.X + w * 0.66f, r.Y + h * 0.66f);
                break;
            }
            case GlyphKind.Disconnect:
            case GlyphKind.Close:
            {
                g.DrawLine(pen, r.X + w * 0.22f, r.Y + h * 0.22f, r.X + w * 0.78f, r.Y + h * 0.78f);
                g.DrawLine(pen, r.X + w * 0.78f, r.Y + h * 0.22f, r.X + w * 0.22f, r.Y + h * 0.78f);
                break;
            }
            case GlyphKind.Minimize:
            {
                g.DrawLine(pen, r.X + w * 0.20f, cy + h * 0.08f, r.X + w * 0.80f, cy + h * 0.08f);
                break;
            }
            case GlyphKind.ChevronDown:
            {
                g.DrawLines(pen, [
                    new PointF(r.X + w * 0.22f, r.Y + h * 0.36f),
                    new PointF(cx, r.Y + h * 0.66f),
                    new PointF(r.X + w * 0.78f, r.Y + h * 0.36f)
                ]);
                break;
            }
            case GlyphKind.ChevronRight:
            {
                g.DrawLines(pen, [
                    new PointF(r.X + w * 0.36f, r.Y + h * 0.22f),
                    new PointF(r.X + w * 0.66f, cy),
                    new PointF(r.X + w * 0.36f, r.Y + h * 0.78f)
                ]);
                break;
            }
            case GlyphKind.Phone:
            {
                Theme.DrawRoundedRect(g, pen, new RectangleF(r.X + w * 0.24f, r.Y + h * 0.08f, w * 0.52f, h * 0.84f), Math.Max(1.6f, w * 0.12f));
                g.DrawLine(pen, cx - w * 0.09f, r.Y + h * 0.78f, cx + w * 0.09f, r.Y + h * 0.78f);
                break;
            }
            case GlyphKind.Laptop:
            {
                Theme.DrawRoundedRect(g, pen, new RectangleF(r.X + w * 0.14f, r.Y + h * 0.16f, w * 0.72f, h * 0.52f), Math.Max(1.4f, w * 0.09f));
                g.DrawLine(pen, r.X + w * 0.06f, r.Y + h * 0.82f, r.X + w * 0.94f, r.Y + h * 0.82f);
                break;
            }
            case GlyphKind.Settings:
            {
                float outerR = w * 0.34f;
                float innerR = w * 0.14f;
                g.DrawEllipse(pen, cx - innerR, cy - innerR, innerR * 2f, innerR * 2f);
                g.DrawEllipse(pen, cx - outerR, cy - outerR, outerR * 2f, outerR * 2f);
                for (int k = 0; k < 6; k++)
                {
                    float ang = k * MathF.PI / 3f;
                    float cos = MathF.Cos(ang);
                    float sin = MathF.Sin(ang);
                    g.DrawLine(pen,
                        cx + cos * (outerR - 0.3f),
                        cy + sin * (outerR - 0.3f),
                        cx + cos * (w * 0.46f),
                        cy + sin * (h * 0.46f));
                }
                break;
            }
            case GlyphKind.Power:
            {
                var arc = new RectangleF(r.X + w * 0.16f, r.Y + h * 0.20f, w * 0.68f, h * 0.68f);
                g.DrawArc(pen, arc, -55f, 290f);
                g.DrawLine(pen, cx, r.Y + h * 0.10f, cx, cy + h * 0.02f);
                break;
            }
            case GlyphKind.Window:
            {
                Theme.DrawRoundedRect(g, pen, new RectangleF(r.X + w * 0.12f, r.Y + h * 0.16f, w * 0.76f, h * 0.68f), Math.Max(1.8f, w * 0.12f));
                g.DrawLine(pen, r.X + w * 0.14f, r.Y + h * 0.38f, r.X + w * 0.86f, r.Y + h * 0.38f);
                break;
            }
            case GlyphKind.Swap:
            {
                // Top arrow right ->
                float y1 = r.Y + h * 0.34f;
                g.DrawLine(pen, r.X + w * 0.16f, y1, r.X + w * 0.84f, y1);
                g.DrawLines(pen, [
                    new PointF(r.X + w * 0.66f, y1 - h * 0.16f),
                    new PointF(r.X + w * 0.84f, y1),
                    new PointF(r.X + w * 0.66f, y1 + h * 0.16f)
                ]);
                // Bottom arrow left <-
                float y2 = r.Y + h * 0.68f;
                g.DrawLine(pen, r.X + w * 0.84f, y2, r.X + w * 0.16f, y2);
                g.DrawLines(pen, [
                    new PointF(r.X + w * 0.34f, y2 - h * 0.16f),
                    new PointF(r.X + w * 0.16f, y2),
                    new PointF(r.X + w * 0.34f, y2 + h * 0.16f)
                ]);
                break;
            }
            case GlyphKind.Bolt:
            {
                PointF[] bolt =
                [
                    new(r.X + w * 0.56f, r.Y + h * 0.10f),
                    new(r.X + w * 0.22f, r.Y + h * 0.54f),
                    new(r.X + w * 0.50f, r.Y + h * 0.54f),
                    new(r.X + w * 0.42f, r.Y + h * 0.90f),
                    new(r.X + w * 0.78f, r.Y + h * 0.44f),
                    new(r.X + w * 0.50f, r.Y + h * 0.44f)
                ];
                g.FillPolygon(brush, bolt);
                break;
            }
            case GlyphKind.Folder:
            {
                PointF[] folder =
                [
                    new(r.X + w * 0.12f, r.Y + h * 0.24f),
                    new(r.X + w * 0.42f, r.Y + h * 0.24f),
                    new(r.X + w * 0.52f, r.Y + h * 0.34f),
                    new(r.X + w * 0.88f, r.Y + h * 0.34f),
                    new(r.X + w * 0.88f, r.Y + h * 0.80f),
                    new(r.X + w * 0.12f, r.Y + h * 0.80f)
                ];
                g.DrawPolygon(pen, folder);
                break;
            }
            case GlyphKind.Rocket:
            {
                // Upward launch arrow inside subtle base arc
                g.DrawLine(pen, cx, r.Y + h * 0.74f, cx, r.Y + h * 0.18f);
                g.DrawLines(pen, [
                    new PointF(r.X + w * 0.28f, r.Y + h * 0.40f),
                    new PointF(cx, r.Y + h * 0.16f),
                    new PointF(r.X + w * 0.72f, r.Y + h * 0.40f)
                ]);
                g.DrawLine(pen, r.X + w * 0.22f, r.Y + h * 0.86f, r.X + w * 0.78f, r.Y + h * 0.86f);
                break;
            }
            case GlyphKind.ExternalLink:
            {
                g.DrawLines(pen, [
                    new PointF(r.X + w * 0.56f, r.Y + h * 0.16f),
                    new PointF(r.X + w * 0.84f, r.Y + h * 0.16f),
                    new PointF(r.X + w * 0.84f, r.Y + h * 0.44f)
                ]);
                g.DrawLine(pen, r.X + w * 0.44f, r.Y + h * 0.56f, r.X + w * 0.84f, r.Y + h * 0.16f);
                g.DrawLines(pen, [
                    new PointF(r.X + w * 0.46f, r.Y + h * 0.24f),
                    new PointF(r.X + w * 0.18f, r.Y + h * 0.24f),
                    new PointF(r.X + w * 0.18f, r.Y + h * 0.82f),
                    new PointF(r.X + w * 0.76f, r.Y + h * 0.82f),
                    new PointF(r.X + w * 0.76f, r.Y + h * 0.54f)
                ]);
                break;
            }
        }
    }
}

/// <summary>
/// Precision monochrome studio signal meter with peak-hold micro-caps (identical physics to Android WaveVisualizerView).
/// </summary>
public sealed class SpectrumVisualizer : Control
{
    private const int BarCount = 24;
    private readonly float[] _display = new float[BarCount];
    private readonly float[] _peaks = new float[BarCount];
    private bool _active;

    public SpectrumVisualizer()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw,
            true);
        BackColor = Theme.BgCard;
    }

    public void UpdateFrame(bool active, ReadOnlySpan<float> levels)
    {
        _active = active;
        if (active)
        {
            int n = Math.Min(BarCount, levels.Length);
            for (int i = 0; i < n; i++)
            {
                float cur = _display[i];
                float t = levels[i];
                float next = t > cur ? cur * 0.28f + t * 0.72f : cur * 0.76f + t * 0.24f;
                _display[i] = next;
                _peaks[i] = next >= _peaks[i] ? next : MathF.Max(next, _peaks[i] - 0.018f);
            }
        }
        else
        {
            for (int i = 0; i < BarCount; i++)
            {
                _display[i] = _display[i] * 0.78f + 0.06f * 0.22f;
                _peaks[i] *= 0.82f;
            }
        }
        Invalidate();
    }

    private Color ResolveSurfaceBackColor() =>
        Parent is ModernCardPanel card ? card.FillColor : (Parent?.BackColor ?? Theme.BgCard);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(ResolveSurfaceBackColor());

        float dpi = DeviceDpi / 96f;
        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var bg = new SolidBrush(Theme.BgWell))
            Theme.FillRoundedRect(g, bg, rect, 8f * dpi);
        using (var border = new Pen(Theme.DividerLine, 1f))
            Theme.DrawRoundedRect(g, border, rect, 8f * dpi);

        float padX = 14f * dpi;
        float padY = 9f * dpi;
        float usableW = Math.Max(10f, Width - padX * 2f);
        float usableH = Math.Max(8f, Height - padY * 2f);
        float cy = Height / 2f;

        float slotW = usableW / BarCount;
        float barW = Math.Clamp(slotW * 0.36f, 2.2f * dpi, 4.0f * dpi);

        using var idleBrush = new SolidBrush(Color.FromArgb(46, 46, 52));
        using var refLine = new Pen(Color.FromArgb(26, 26, 30), 1f);
        using var peakBrush = new SolidBrush(Color.FromArgb(145, 244, 244, 245));

        g.DrawLine(refLine, padX, cy, Width - padX, cy);

        for (int i = 0; i < BarCount; i++)
        {
            float lvl = _active ? Math.Clamp(_display[i], 0.06f, 1.0f) : 0.07f;
            float bh = Math.Max(3.5f * dpi, usableH * lvl);
            float bx = padX + i * slotW + (slotW - barW) / 2f;
            float by = cy - bh / 2f;

            if (_active)
            {
                int alpha = Math.Clamp((int)(145 + lvl * 110), 145, 255);
                using var activeBrush = new SolidBrush(Color.FromArgb(alpha, 244, 244, 245));
                Theme.FillRoundedRect(g, activeBrush, new RectangleF(bx, by, barW, bh), barW / 2f);

                float pk = _peaks[i];
                if (pk > lvl + 0.05f && pk > 0.14f)
                {
                    float ph = usableH * Math.Clamp(pk, 0.06f, 1.0f);
                    float capH = Math.Max(1.8f * dpi, barW * 0.55f);
                    float topY = cy - ph / 2f - capH * 0.4f;
                    float botY = cy + ph / 2f - capH * 0.6f;
                    Theme.FillRoundedRect(g, peakBrush, new RectangleF(bx, topY, barW, capH), capH / 2f);
                    Theme.FillRoundedRect(g, peakBrush, new RectangleF(bx, botY, barW, capH), capH / 2f);
                }
            }
            else
            {
                Theme.FillRoundedRect(g, idleBrush, new RectangleF(bx, by, barW, bh), barW / 2f);
            }
        }
    }
}

public sealed class ModernSlider : Control
{
    private float _value = 1.0f;
    private bool _dragging;
    private bool _hovered;

    public event EventHandler? ValueChanged;
    public event EventHandler? ValueCommitted;

    public float Value
    {
        get => _value;
        set
        {
            float clamped = Math.Clamp(value, 0f, 1f);
            if (Math.Abs(clamped - _value) < 0.0005f) return;
            _value = clamped;
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void SetValueSilently(float value)
    {
        float clamped = Math.Clamp(value, 0f, 1f);
        if (Math.Abs(clamped - _value) < 0.0005f) return;
        _value = clamped;
        Invalidate();
    }

    public bool MutedVisual { get; set; }

    public ModernSlider()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw,
            true);
        Cursor = Cursors.Hand;
        BackColor = Theme.BgCard;
    }

    protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            _dragging = true;
            Capture = true;
            SetFromMouseX(e.X);
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_dragging) SetFromMouseX(e.X);
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (_dragging)
        {
            _dragging = false;
            Capture = false;
            Invalidate();
            ValueCommitted?.Invoke(this, EventArgs.Empty);
        }
        base.OnMouseUp(e);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        Value = Math.Clamp(_value + (e.Delta > 0 ? 0.05f : -0.05f), 0f, 1f);
        ValueCommitted?.Invoke(this, EventArgs.Empty);
        base.OnMouseWheel(e);
    }

    private void SetFromMouseX(int mouseX)
    {
        float pad = 8f * (DeviceDpi / 96f);
        float w = Math.Max(1f, Width - pad * 2f);
        Value = Math.Clamp((mouseX - pad) / w, 0f, 1f);
    }

    private Color ResolveSurfaceBackColor() =>
        Parent is ModernCardPanel card ? card.FillColor : (Parent?.BackColor ?? Theme.BgCard);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(ResolveSurfaceBackColor());

        float dpi = DeviceDpi / 96f;
        float pad = 8f * dpi;
        float trackH = 4f * dpi;
        float trackW = Math.Max(4f, Width - pad * 2f);
        float cy = Height / 2f;
        var trackRect = new RectangleF(pad, cy - trackH / 2f, trackW, trackH);

        using (var trackBrush = new SolidBrush(Theme.BgControl))
            Theme.FillRoundedRect(g, trackBrush, trackRect, trackH / 2f);

        float fillW = trackW * (MutedVisual ? 0f : _value);
        if (fillW > 1f)
        {
            var fillRect = new RectangleF(pad, cy - trackH / 2f, Math.Max(trackH, fillW), trackH);
            using var fillBrush = new SolidBrush(Theme.AccentPrimary);
            Theme.FillRoundedRect(g, fillBrush, fillRect, trackH / 2f);
        }

        float thumbR = (_dragging || _hovered ? 6.6f : 5.6f) * dpi;
        float thumbX = pad + trackW * _value;
        using var thumbBrush = new SolidBrush(MutedVisual ? Theme.TextMuted : Theme.AccentPrimary);
        g.FillEllipse(thumbBrush, thumbX - thumbR, cy - thumbR, thumbR * 2f, thumbR * 2f);
    }
}

public sealed class SegmentedSwitch : Control
{
    private string[] _items = ["低延迟", "均衡", "高稳定"];
    private int _selectedIndex = 1;
    private int _hoverIndex = -1;

    public event EventHandler? SelectedIndexChanged;

    public string[] Items
    {
        get => _items;
        set { _items = value; Invalidate(); }
    }

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            int clamped = Math.Clamp(value, 0, Math.Max(0, _items.Length - 1));
            if (clamped == _selectedIndex) return;
            _selectedIndex = clamped;
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void SetSelectedIndexSilently(int value)
    {
        int clamped = Math.Clamp(value, 0, Math.Max(0, _items.Length - 1));
        if (clamped == _selectedIndex) return;
        _selectedIndex = clamped;
        Invalidate();
    }

    public SegmentedSwitch()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw,
            true);
        Cursor = Cursors.Hand;
        Font = Theme.FontUi(8.8f, FontStyle.Regular);
        BackColor = Theme.BgCard;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int idx = HitIndex(e.X);
        if (idx != _hoverIndex)
        {
            _hoverIndex = idx;
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hoverIndex = -1;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            int idx = HitIndex(e.X);
            if (idx >= 0) SelectedIndex = idx;
        }
        base.OnMouseDown(e);
    }

    private int HitIndex(int x)
    {
        if (_items.Length == 0 || Width <= 0) return -1;
        int idx = (int)(x / (Width / (float)_items.Length));
        return Math.Clamp(idx, 0, _items.Length - 1);
    }

    private Color ResolveSurfaceBackColor() =>
        Parent is ModernCardPanel card ? card.FillColor : (Parent?.BackColor ?? Theme.BgCard);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(ResolveSurfaceBackColor());

        float dpi = DeviceDpi / 96f;
        var outer = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var bg = new SolidBrush(Theme.BgWell))
            Theme.FillRoundedRect(g, bg, outer, 9f * dpi);
        using (var border = new Pen(Theme.BorderSubtle, 1f))
            Theme.DrawRoundedRect(g, border, outer, 9f * dpi);

        if (_items.Length == 0) return;

        float pad = 3f * dpi;
        float segW = (Width - pad * 2f) / _items.Length;
        float segH = Height - pad * 2f;

        for (int i = 0; i < _items.Length; i++)
        {
            var segRect = new RectangleF(pad + i * segW, pad, segW, segH);
            bool selected = i == _selectedIndex;
            bool hovered = i == _hoverIndex && !selected;

            if (selected)
            {
                using var fill = new SolidBrush(Theme.BgControlHover);
                Theme.FillRoundedRect(g, fill, segRect, 7f * dpi);
                using var pen = new Pen(Theme.BorderStrong, 1f);
                Theme.DrawRoundedRect(g, pen, segRect, 7f * dpi);
            }
            else if (hovered)
            {
                using var fill = new SolidBrush(Color.FromArgb(24, 24, 28));
                Theme.FillRoundedRect(g, fill, segRect, 7f * dpi);
            }

            Color fg = selected ? Theme.TextPrimary : hovered ? Theme.TextPrimary : Theme.TextSecondary;
            using var font = selected ? Theme.FontUi(Font.Size, FontStyle.Bold) : Theme.FontUi(Font.Size, FontStyle.Regular);
            TextRenderer.DrawText(
                g,
                _items[i],
                font,
                Rectangle.Round(segRect),
                fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
}

public sealed class ModernDropdownButton : Control
{
    private bool _hovered;

    public ModernDropdownButton()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw,
            true);
        Cursor = Cursors.Hand;
        Font = Theme.FontUi(9f, FontStyle.Regular);
        BackColor = Theme.BgCard;
    }

    protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

    private Color ResolveSurfaceBackColor() =>
        Parent is ModernCardPanel card ? card.FillColor : (Parent?.BackColor ?? Theme.BgCard);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(ResolveSurfaceBackColor());

        float dpi = DeviceDpi / 96f;
        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var bg = new SolidBrush(_hovered ? Theme.BgControlHover : Theme.BgControl))
            Theme.FillRoundedRect(g, bg, rect, 8f * dpi);
        using (var border = new Pen(_hovered ? Theme.BorderStrong : Theme.BorderSubtle, 1f))
            Theme.DrawRoundedRect(g, border, rect, 8f * dpi);

        int padL = (int)(11 * dpi);
        int chevronArea = (int)(26 * dpi);
        var textRect = new Rectangle(padL, 0, Math.Max(10, Width - padL - chevronArea), Height);
        TextRenderer.DrawText(
            g,
            Text,
            Font,
            textRect,
            Theme.TextPrimary,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);

        float gs = 11f * dpi;
        var gRect = new RectangleF(Width - chevronArea + (chevronArea - gs) / 2f - 2f * dpi, (Height - gs) / 2f, gs, gs);
        ModernButton.DrawGlyph(g, GlyphKind.ChevronDown, gRect, Theme.TextSecondary);
    }
}

public sealed class ModernToggleSwitch : Control
{
    private bool _checked;
    private bool _hovered;

    public event EventHandler? CheckedChanged;

    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            Invalidate();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void SetCheckedSilently(bool value)
    {
        if (_checked == value) return;
        _checked = value;
        Invalidate();
    }

    public ModernToggleSwitch()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw,
            true);
        Cursor = Cursors.Hand;
        BackColor = Theme.BgCard;
        TabStop = true;
    }

    protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnEnabledChanged(EventArgs e) { Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnClick(EventArgs e)
    {
        if (Enabled) Checked = !Checked;
        base.OnClick(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Enabled && e.KeyCode is Keys.Enter or Keys.Space)
        {
            Checked = !Checked;
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    private Color ResolveSurfaceBackColor() =>
        Parent is ModernCardPanel card ? card.FillColor : (Parent?.BackColor ?? Theme.BgCard);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(ResolveSurfaceBackColor());

        float dpi = DeviceDpi / 96f;
        float trackH = Math.Min(Height - 2f, 20f * dpi);
        float trackW = Math.Min(Width - 2f, 36f * dpi);
        float tx = (Width - trackW) / 2f;
        float ty = (Height - trackH) / 2f;
        var trackRect = new RectangleF(tx, ty, trackW, trackH);

        Color trackFill = !Enabled
            ? Color.FromArgb(22, 22, 26)
            : _checked
                ? (_hovered ? Theme.AccentPrimaryHover : Theme.AccentPrimary)
                : (_hovered ? Theme.BgControlHover : Theme.BgControl);

        Color trackBorder = !Enabled
            ? Theme.DividerLine
            : _checked
                ? Theme.AccentPrimary
                : (_hovered ? Theme.BorderStrong : Theme.BorderSubtle);

        using (var tb = new SolidBrush(trackFill))
            Theme.FillRoundedRect(g, tb, trackRect, trackH / 2f);
        using (var tp = new Pen(trackBorder, 1f))
            Theme.DrawRoundedRect(g, tp, trackRect, trackH / 2f);

        float pad = 3f * dpi;
        float knobD = trackH - pad * 2f;
        float knobX = _checked ? (tx + trackW - pad - knobD) : (tx + pad);
        float knobY = ty + pad;

        Color knobColor = !Enabled
            ? Theme.TextMuted
            : _checked
                ? Theme.TextOnPrimary
                : Theme.TextSecondary;

        using var kb = new SolidBrush(knobColor);
        g.FillEllipse(kb, knobX, knobY, knobD, knobD);
    }
}

public sealed record MenuItemMeta(
    GlyphKind Glyph = GlyphKind.None,
    bool IsDanger = false,
    bool IsHeader = false,
    string? Subtitle = null,
    string? RightHint = null,
    Color? StatusDotColor = null,
    string? VersionPill = null);

/// <summary>
/// Studio-grade dark context menu with Windows 11 DWM rounded corners, crisp vector icons,
/// status header rendering, and generous High-DPI item spacing.
/// </summary>
public sealed class DarkContextMenuStrip : ContextMenuStrip
{
    private static float GetDpiScale()
    {
        try
        {
            using var g = Graphics.FromHwnd(IntPtr.Zero);
            return Math.Max(1f, g.DpiX / 96f);
        }
        catch
        {
            return 1f;
        }
    }

    private static int ScalePx(int px, float dpi) => (int)Math.Round(px * dpi);

    public DarkContextMenuStrip()
    {
        float dpi = GetDpiScale();
        Renderer = new DarkToolStripRenderer();
        BackColor = Theme.BgCard;
        ForeColor = Theme.TextPrimary;
        Font = Theme.FontUi(9.0f, FontStyle.Regular);
        ShowImageMargin = false;
        ShowCheckMargin = false;
        DropShadowEnabled = true;
        Padding = new Padding(ScalePx(4, dpi), ScalePx(5, dpi), ScalePx(4, dpi), ScalePx(5, dpi));
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyModernMenuChrome(Handle);
    }

    protected override void OnOpening(System.ComponentModel.CancelEventArgs e)
    {
        base.OnOpening(e);
        if (IsHandleCreated) Theme.ApplyModernMenuChrome(Handle);
        ApplyChromeToSubmenus(Items);
    }

    private static void ApplyChromeToSubmenus(ToolStripItemCollection items)
    {
        float dpi = GetDpiScale();
        foreach (ToolStripItem item in items)
        {
            if (item is ToolStripMenuItem mi && mi.HasDropDownItems && mi.DropDown is ToolStripDropDownMenu sub)
            {
                sub.ShowImageMargin = false;
                sub.ShowCheckMargin = false;
                sub.BackColor = Theme.BgCard;
                sub.ForeColor = Theme.TextPrimary;
                sub.Font = Theme.FontUi(9.0f, FontStyle.Regular);
                sub.Padding = new Padding(ScalePx(4, dpi), ScalePx(5, dpi), ScalePx(4, dpi), ScalePx(5, dpi));
                sub.Opening -= OnSubMenuOpening;
                sub.Opening += OnSubMenuOpening;
                ApplyChromeToSubmenus(mi.DropDownItems);
            }
        }
    }

    private static void OnSubMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (sender is ToolStripDropDownMenu sub && sub.IsHandleCreated)
        {
            Theme.ApplyModernMenuChrome(sub.Handle);
        }
    }

    public static ToolStripMenuItem CreateItem(
        string text,
        GlyphKind glyph = GlyphKind.None,
        EventHandler? onClick = null,
        bool isDanger = false,
        string? rightHint = null,
        int minWidth = 236)
    {
        float dpi = GetDpiScale();
        var item = new ToolStripMenuItem(text, null, onClick)
        {
            AutoSize = false,
            Size = new Size(ScalePx(minWidth, dpi), ScalePx(32, dpi)),
            Tag = new MenuItemMeta(Glyph: glyph, IsDanger: isDanger, RightHint: rightHint)
        };
        return item;
    }

    public static ToolStripMenuItem CreateHeaderItem(
        string title,
        string subtitle,
        Color dotColor,
        string? versionPill = null,
        int minWidth = 248)
    {
        float dpi = GetDpiScale();
        return new ToolStripMenuItem(title)
        {
            Enabled = false,
            AutoSize = false,
            Size = new Size(ScalePx(minWidth, dpi), ScalePx(52, dpi)),
            Tag = new MenuItemMeta(
                IsHeader: true,
                Subtitle: subtitle,
                StatusDotColor: dotColor,
                VersionPill: versionPill)
        };
    }

    public static ToolStripSeparator CreateSeparator()
    {
        float dpi = GetDpiScale();
        return new ToolStripSeparator
        {
            AutoSize = false,
            Height = ScalePx(9, dpi)
        };
    }
}

public sealed class DarkToolStripRenderer : ToolStripProfessionalRenderer
{
    public DarkToolStripRenderer() : base(new DarkColorTable())
    {
        RoundedEdges = false;
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var brush = new SolidBrush(Theme.BgCard);
        e.Graphics.FillRectangle(brush, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        // On Windows 11, DWM draws the native rounded border via DWMWA_BORDER_COLOR;
        // on Windows 10, draw a crisp 1px border manually.
        if (Theme.IsWindows11OrGreater) return;
        using var pen = new Pen(Theme.BorderStrong, 1f);
        e.Graphics.DrawRectangle(pen, 0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var meta = e.Item.Tag as MenuItemMeta;
        if (meta is { IsHeader: true }) return;

        float dpi = Math.Max(1f, g.DpiX / 96f);
        float insetX = 3f * dpi;
        float insetY = 1f * dpi;
        var rect = new RectangleF(insetX, insetY, e.Item.Width - insetX * 2f, e.Item.Height - insetY * 2f);
        if (e.Item.Selected && e.Item.Enabled)
        {
            Color hoverBg = meta is { IsDanger: true }
                ? Theme.StatusDangerBg
                : Theme.BgControlHover;
            using var brush = new SolidBrush(hoverBg);
            Theme.FillRoundedRect(g, brush, rect, 6f * dpi);
        }
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        float dpi = Math.Max(1f, g.DpiX / 96f);
        int S(float v) => (int)Math.Round(v * dpi);

        var meta = e.Item.Tag as MenuItemMeta;
        if (meta is { IsHeader: true })
        {
            RenderHeaderItem(g, e.Item, meta, dpi);
            return;
        }

        var bounds = new Rectangle(0, 0, e.Item.Width, e.Item.Height);
        bool enabled = e.Item.Enabled;
        bool selected = e.Item.Selected && enabled;
        bool isChecked = e.Item is ToolStripMenuItem mi && mi.Checked;
        bool isDanger = meta is { IsDanger: true };
        bool hasDropDown = e.Item is ToolStripMenuItem dmi && dmi.HasDropDownItems;
        GlyphKind glyph = meta?.Glyph ?? GlyphKind.None;

        Color fg = !enabled
            ? Theme.TextMuted
            : isDanger
                ? Theme.StatusDanger
                : Theme.TextPrimary;

        Color iconColor = !enabled
            ? Color.FromArgb(72, 72, 80)
            : isDanger
                ? Theme.StatusDanger
                : (selected || isChecked ? Theme.TextPrimary : Theme.TextSecondary);

        int leftX = S(12);
        float iconSize = 13.5f * dpi;
        if (glyph != GlyphKind.None)
        {
            var gRect = new RectangleF(leftX, (bounds.Height - iconSize) / 2f, iconSize, iconSize);
            ModernButton.DrawGlyph(g, glyph, gRect, iconColor);
            leftX += (int)Math.Ceiling(iconSize) + S(10);
        }
        else if (isChecked)
        {
            var gRect = new RectangleF(leftX, (bounds.Height - iconSize) / 2f, iconSize, iconSize);
            ModernButton.DrawGlyph(g, GlyphKind.Check, gRect, Theme.StatusLive);
            leftX += (int)Math.Ceiling(iconSize) + S(10);
        }
        else if (e.Item is ToolStripMenuItem anyMi && anyMi.Owner is ToolStripDropDownMenu)
        {
            // Keep consistent left alignment in checkable submenus.
            leftX += (int)Math.Ceiling(iconSize) + S(10);
        }

        int rightReserved = S(12);
        if (hasDropDown)
        {
            rightReserved += S(16);
        }
        else if (isChecked && glyph != GlyphKind.None)
        {
            // When an item has BOTH a left icon and a Checked state (e.g. Mute / Auto-start),
            // render a crisp green status dot on the right.
            float dotD = 6.2f * dpi;
            float dx = bounds.Width - 13f * dpi - dotD;
            float dy = (bounds.Height - dotD) / 2f;
            using var dotBrush = new SolidBrush(Theme.StatusLive);
            g.FillEllipse(dotBrush, dx, dy, dotD, dotD);
            rightReserved += S(16);
        }

        if (!string.IsNullOrWhiteSpace(meta?.RightHint))
        {
            using var hintFont = Theme.FontMono(7.8f, FontStyle.Regular);
            var hintSize = TextRenderer.MeasureText(meta.RightHint, hintFont, new Size(S(140), bounds.Height), TextFormatFlags.NoPadding);
            var hintRect = new Rectangle(bounds.Width - rightReserved - hintSize.Width - S(2), 0, hintSize.Width + S(2), bounds.Height);
            TextRenderer.DrawText(
                g,
                meta.RightHint,
                hintFont,
                hintRect,
                isChecked && glyph != GlyphKind.None ? Theme.StatusLive : Theme.TextMuted,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            rightReserved += hintSize.Width + S(10);
        }

        var textRect = new Rectangle(leftX, 0, Math.Max(S(16), bounds.Width - leftX - rightReserved), bounds.Height);
        TextRenderer.DrawText(
            g,
            e.Item.Text,
            e.Item.Font,
            textRect,
            fg,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
    }

    private static void RenderHeaderItem(Graphics g, ToolStripItem item, MenuItemMeta meta, float dpi)
    {
        int S(float v) => (int)Math.Round(v * dpi);
        int w = item.Width;
        int h = item.Height;

        // Subtle recessed card surface for the status header
        var cardRect = new RectangleF(4f * dpi, 2f * dpi, w - 8f * dpi, h - 4f * dpi);
        using (var bg = new SolidBrush(Theme.BgWell))
            Theme.FillRoundedRect(g, bg, cardRect, 7f * dpi);
        using (var border = new Pen(Theme.DividerLine, 1f))
            Theme.DrawRoundedRect(g, border, cardRect, 7f * dpi);

        Color dotColor = meta.StatusDotColor ?? Theme.StatusIdle;
        float dotCx = 18f * dpi;
        float dotCy = 18f * dpi;
        float dotR = 3.5f * dpi;
        if (dotColor != Theme.StatusIdle)
        {
            float haloR = 6.5f * dpi;
            using var halo = new SolidBrush(Color.FromArgb(46, dotColor.R, dotColor.G, dotColor.B));
            g.FillEllipse(halo, dotCx - haloR, dotCy - haloR, haloR * 2f, haloR * 2f);
        }
        using (var core = new SolidBrush(dotColor))
            g.FillEllipse(core, dotCx - dotR, dotCy - dotR, dotR * 2f, dotR * 2f);

        int rightPad = S(12);
        if (!string.IsNullOrWhiteSpace(meta.VersionPill))
        {
            using var pillFont = Theme.FontMono(7.2f, FontStyle.Regular);
            var pillSz = TextRenderer.MeasureText(meta.VersionPill, pillFont, new Size(S(84), S(20)), TextFormatFlags.NoPadding);
            int pw = pillSz.Width + S(10);
            int ph = S(18);
            var pillRect = new RectangleF(w - rightPad - pw, 9f * dpi, pw, ph);
            using (var pb = new SolidBrush(Theme.BgControl))
                Theme.FillRoundedRect(g, pb, pillRect, ph / 2f);
            using (var pp = new Pen(Theme.BorderSubtle, 1f))
                Theme.DrawRoundedRect(g, pp, pillRect, ph / 2f);
            TextRenderer.DrawText(
                g,
                meta.VersionPill,
                pillFont,
                Rectangle.Round(pillRect),
                Theme.TextSecondary,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            rightPad += pw + S(6);
        }

        using (var titleFont = Theme.FontDisplay(9.2f, FontStyle.Bold))
        {
            var titleRect = new Rectangle(S(29), S(6), Math.Max(S(20), w - S(29) - rightPad), S(23));
            TextRenderer.DrawText(
                g,
                item.Text,
                titleFont,
                titleRect,
                Theme.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }

        if (!string.IsNullOrWhiteSpace(meta.Subtitle))
        {
            using var subFont = Theme.FontMono(7.6f, FontStyle.Regular);
            var subRect = new Rectangle(S(14), S(28), Math.Max(S(20), w - S(26)), S(18));
            TextRenderer.DrawText(
                g,
                meta.Subtitle,
                subFont,
                subRect,
                Theme.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float dpi = Math.Max(1f, g.DpiX / 96f);
        Color color = e.Item is { Enabled: true, Selected: true }
            ? Theme.TextPrimary
            : Theme.TextSecondary;
        float sz = 10f * dpi;
        float x = e.Item != null ? e.Item.Width - 20f * dpi : e.ArrowRectangle.X;
        float y = e.Item != null ? (e.Item.Height - sz) / 2f : e.ArrowRectangle.Y + (e.ArrowRectangle.Height - sz) / 2f;
        ModernButton.DrawGlyph(g, GlyphKind.ChevronRight, new RectangleF(x, y, sz, sz), color);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        float dpi = Math.Max(1f, e.Graphics.DpiX / 96f);
        int y = e.Item.Height / 2;
        int inset = (int)Math.Round(10 * dpi);
        using var pen = new Pen(Theme.DividerLine, 1f);
        e.Graphics.DrawLine(pen, inset, y, e.Item.Width - inset, y);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        // Handled directly inside OnRenderItemText for unified vector alignment.
    }

    protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
    {
        // Handled directly inside OnRenderItemText for crisp DPI-aware vector icons.
    }

    private sealed class DarkColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Theme.BgCard;
        public override Color ImageMarginGradientBegin => Theme.BgCard;
        public override Color ImageMarginGradientMiddle => Theme.BgCard;
        public override Color ImageMarginGradientEnd => Theme.BgCard;
        public override Color MenuBorder => Theme.BorderStrong;
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => Theme.BgControlHover;
        public override Color SeparatorDark => Theme.DividerLine;
        public override Color SeparatorLight => Theme.DividerLine;
    }
}
