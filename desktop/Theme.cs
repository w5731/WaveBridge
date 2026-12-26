using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace WaveBridge;

public static class Theme
{
    // Obsidian Studio Palette: Deep Midnight Slate Surfaces + Machined Specular Rims + Acoustic Cyan-Teal Accent
    public static readonly Color BgCanvas = Color.FromArgb(10, 13, 18);          // #0A0D12
    public static readonly Color BgCard = Color.FromArgb(18, 22, 31);            // #12161F
    public static readonly Color BgCardTop = Color.FromArgb(23, 28, 40);         // #171C28
    public static readonly Color BgCardBottom = Color.FromArgb(15, 19, 27);      // #0F131B
    public static readonly Color BgCardElevated = Color.FromArgb(24, 29, 41);    // #181D29
    public static readonly Color BgWell = Color.FromArgb(11, 14, 20);            // #0B0E14
    public static readonly Color BgControl = Color.FromArgb(26, 32, 45);         // #1A202D
    public static readonly Color BgControlTop = Color.FromArgb(31, 38, 54);      // #1F2636
    public static readonly Color BgControlHover = Color.FromArgb(35, 43, 60);    // #232B3C
    public static readonly Color BgControlPress = Color.FromArgb(43, 52, 72);    // #2B3448

    public static readonly Color BorderSubtle = Color.FromArgb(35, 42, 58);      // #232A3A
    public static readonly Color BorderStrong = Color.FromArgb(52, 64, 88);      // #344058
    public static readonly Color BorderSpecular = Color.FromArgb(36, 255, 255, 255);
    public static readonly Color BorderEdgeFade = Color.FromArgb(10, 255, 255, 255);
    public static readonly Color DividerLine = Color.FromArgb(28, 35, 49);       // #1C2331

    // Signature Acoustic Accent (Luminous Sky-Cyan -> Precision Teal)
    public static readonly Color AccentStart = Color.FromArgb(56, 189, 248);     // #38BDF8
    public static readonly Color AccentEnd = Color.FromArgb(45, 212, 191);       // #2DD4BF
    public static readonly Color AccentPrimary = AccentStart;
    public static readonly Color AccentPrimaryHover = Color.FromArgb(103, 210, 252);
    public static readonly Color AccentSoftBg = Color.FromArgb(20, 38, 52);      // Deep frosted cyan glass
    public static readonly Color AccentSoftHover = Color.FromArgb(25, 48, 66);
    public static readonly Color AccentSoftBorder = Color.FromArgb(105, 56, 189, 248);
    public static readonly Color AccentSoftText = Color.FromArgb(224, 242, 254); // #E0F2FE
    public static readonly Color TextOnPrimary = Color.FromArgb(6, 19, 26);      // #06131A

    // Refined Semantic Status Colors
    public static readonly Color StatusLive = Color.FromArgb(52, 211, 153);      // #34D399
    public static readonly Color StatusLiveBg = Color.FromArgb(14, 41, 34);      // #0E2922
    public static readonly Color StatusIdle = Color.FromArgb(100, 116, 139);     // #64748B
    public static readonly Color StatusWarn = Color.FromArgb(251, 191, 36);      // #FBBF24
    public static readonly Color StatusWarnBg = Color.FromArgb(41, 33, 14);      // #29210E
    public static readonly Color StatusDanger = Color.FromArgb(251, 113, 133);   // #FB7185
    public static readonly Color StatusDangerBg = Color.FromArgb(44, 21, 27);    // #2C151B

    // Crisp Typography Colors
    public static readonly Color TextPrimary = Color.FromArgb(241, 245, 249);    // #F1F5F9
    public static readonly Color TextSecondary = Color.FromArgb(148, 163, 184);  // #94A3B8
    public static readonly Color TextMuted = Color.FromArgb(100, 116, 139);      // #64748B

    public static readonly string UiFontFamily = PickFont("Segoe UI Variable Text", "Microsoft YaHei UI", "Segoe UI");
    public static readonly string DisplayFontFamily = PickFont("Segoe UI Variable Display", "Microsoft YaHei UI", "Segoe UI");
    public static readonly string MonoFontFamily = PickFont("Cascadia Mono", "Consolas", "Courier New");

    private static string PickFont(params string[] candidates)
    {
        foreach (var name in candidates)
        {
            using var test = new Font(name, 9f, FontStyle.Regular, GraphicsUnit.Point);
            if (string.Equals(test.Name, name, StringComparison.OrdinalIgnoreCase))
                return name;
        }
        return SystemFonts.MessageBoxFont?.Name ?? "Segoe UI";
    }

    public static Font FontUi(float sizePt, FontStyle style = FontStyle.Regular) =>
        new(UiFontFamily, sizePt, style, GraphicsUnit.Point);

    public static Font FontDisplay(float sizePt, FontStyle style = FontStyle.Bold) =>
        new(DisplayFontFamily, sizePt, style, GraphicsUnit.Point);

    public static Font FontMono(float sizePt, FontStyle style = FontStyle.Regular) =>
        new(MonoFontFamily, sizePt, style, GraphicsUnit.Point);

    public static GraphicsPath CreateRoundedRect(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        float r = Math.Min(radius, Math.Min(rect.Width, rect.Height) / 2f);
        if (r <= 0.5f)
        {
            path.AddRectangle(rect);
            return path;
        }

        float d = r * 2f;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void FillRoundedRect(Graphics g, Brush brush, RectangleF rect, float radius)
    {
        using var path = CreateRoundedRect(rect, radius);
        g.FillPath(brush, path);
    }

    public static void DrawRoundedRect(Graphics g, Pen pen, RectangleF rect, float radius)
    {
        using var path = CreateRoundedRect(rect, radius);
        g.DrawPath(pen, path);
    }

    /// <summary>
    /// Paints a machined Obsidian Glass card surface with subtle vertical gradient,
    /// optional soft top ambient glow, and a specular top-lit rim border.
    /// </summary>
    public static void PaintSurfaceCard(
        Graphics g,
        RectangleF rect,
        float radius,
        Color? ambientGlow = null,
        bool emphasized = false)
    {
        if (rect.Width < 2f || rect.Height < 2f) return;

        using var path = CreateRoundedRect(rect, radius);

        using (var bgGrad = new LinearGradientBrush(
            new PointF(rect.X, rect.Y),
            new PointF(rect.X, rect.Bottom),
            BgCardTop,
            BgCardBottom))
        {
            g.FillPath(bgGrad, path);
        }

        if (ambientGlow.HasValue)
        {
            var prevClip = g.Clip;
            g.SetClip(path, CombineMode.Intersect);
            try
            {
                Color c = ambientGlow.Value;
                using var glowPath = new GraphicsPath();
                float gw = rect.Width * 1.15f;
                float gh = Math.Min(rect.Height * 0.95f, 150f);
                glowPath.AddEllipse(rect.X + (rect.Width - gw) / 2f, rect.Y - gh * 0.55f, gw, gh);
                using var pgb = new PathGradientBrush(glowPath)
                {
                    CenterColor = Color.FromArgb(30, c.R, c.G, c.B),
                    SurroundColors = [Color.FromArgb(0, c.R, c.G, c.B)]
                };
                g.FillPath(pgb, glowPath);
            }
            finally
            {
                g.Clip = prevClip;
                prevClip.Dispose();
            }
        }

        Color rimTop = emphasized && ambientGlow.HasValue
            ? Color.FromArgb(72, ambientGlow.Value.R, ambientGlow.Value.G, ambientGlow.Value.B)
            : Color.FromArgb(38, 255, 255, 255);
        Color rimBottom = Color.FromArgb(12, 255, 255, 255);

        using var rimGrad = new LinearGradientBrush(
            new PointF(rect.X, rect.Y),
            new PointF(rect.X, rect.Bottom),
            rimTop,
            rimBottom);
        using var rimPen = new Pen(rimGrad, 1f);
        g.DrawPath(rimPen, path);
    }

    public static void FillAccentGradient(Graphics g, RectangleF rect, float radius, bool hovered = false, bool pressed = false)
    {
        if (rect.Width < 2f || rect.Height < 2f) return;
        Color c1 = pressed
            ? Color.FromArgb(38, 162, 219)
            : hovered
                ? Color.FromArgb(90, 204, 252)
                : AccentStart;
        Color c2 = pressed
            ? Color.FromArgb(32, 182, 165)
            : hovered
                ? Color.FromArgb(74, 224, 206)
                : AccentEnd;

        using var path = CreateRoundedRect(rect, radius);
        using (var grad = new LinearGradientBrush(
            new PointF(rect.X, rect.Y),
            new PointF(rect.Right, rect.Bottom),
            c1,
            c2))
        {
            g.FillPath(grad, path);
        }

        // Subtle machined top highlight sheen inside CTA pill
        var inner = RectangleF.Inflate(rect, -0.75f, -0.75f);
        using var sheenGrad = new LinearGradientBrush(
            new PointF(inner.X, inner.Y),
            new PointF(inner.X, inner.Bottom),
            Color.FromArgb(75, 255, 255, 255),
            Color.FromArgb(0, 255, 255, 255));
        using var sheenPen = new Pen(sheenGrad, 1f);
        DrawRoundedRect(g, sheenPen, inner, Math.Max(1f, radius - 0.75f));
    }

    // Windows 11 DWM rounded corners & dark shadow frame
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWCP_ROUND = 2;
    private const int DWMWCP_ROUNDSMALL = 3;

    public static bool IsWindows11OrGreater =>
        OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);

    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS
    {
        public int Left, Right, Top, Bottom;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);

    [DllImport("user32.dll")]
    public static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    public const int WM_NCLBUTTONDOWN = 0xA1;
    public static readonly IntPtr HT_CAPTION = (IntPtr)0x2;

    public static void ApplyModernWindowChrome(IntPtr hwnd)
    {
        try
        {
            int dark = 1;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

            int round = DWMWCP_ROUND;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));

            int borderColor = BorderStrong.R | (BorderStrong.G << 8) | (BorderStrong.B << 16);
            _ = DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));

            var margins = new MARGINS { Left = 1, Right = 1, Top = 1, Bottom = 1 };
            _ = DwmExtendFrameIntoClientArea(hwnd, ref margins);
        }
        catch
        {
            // Gracefully ignore on older Windows 10 builds.
        }
    }

    public static bool ApplyModernMenuChrome(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        try
        {
            int dark = 1;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

            if (!IsWindows11OrGreater) return false;

            int round = DWMWCP_ROUNDSMALL;
            int hrRound = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));

            int borderColor = BorderStrong.R | (BorderStrong.G << 8) | (BorderStrong.B << 16);
            _ = DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));

            return hrRound == 0;
        }
        catch
        {
            return false;
        }
    }
}
