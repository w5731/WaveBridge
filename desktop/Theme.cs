using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace WaveBridge;

public static class Theme
{
    // Minimalist Modern Tech Palette: Pure Neutral Carbon & Precision Monochrome
    public static readonly Color BgCanvas = Color.FromArgb(9, 9, 11);           // #09090B
    public static readonly Color BgCard = Color.FromArgb(18, 18, 20);           // #121214
    public static readonly Color BgCardElevated = Color.FromArgb(22, 22, 25);   // #161619
    public static readonly Color BgWell = Color.FromArgb(13, 13, 15);           // #0D0D0F
    public static readonly Color BgControl = Color.FromArgb(26, 26, 30);        // #1A1A1E
    public static readonly Color BgControlHover = Color.FromArgb(36, 36, 42);   // #24242A
    public static readonly Color BgControlPress = Color.FromArgb(46, 46, 53);   // #2E2E35

    public static readonly Color BorderSubtle = Color.FromArgb(36, 36, 40);     // #242428
    public static readonly Color BorderStrong = Color.FromArgb(58, 58, 66);     // #3A3A42
    public static readonly Color DividerLine = Color.FromArgb(29, 29, 33);      // #1D1D21

    // High-contrast Monochrome Primary Accent (no neon gradients)
    public static readonly Color AccentPrimary = Color.FromArgb(250, 250, 250); // #FAFAFA
    public static readonly Color AccentPrimaryHover = Color.FromArgb(228, 228, 231);
    public static readonly Color TextOnPrimary = Color.FromArgb(9, 9, 11);

    // Surgical Functional Status Colors (used strictly for state dots / semantic badges)
    public static readonly Color StatusLive = Color.FromArgb(34, 197, 94);      // #22C55E
    public static readonly Color StatusLiveBg = Color.FromArgb(17, 36, 24);     // #112418
    public static readonly Color StatusIdle = Color.FromArgb(113, 113, 122);    // #71717A
    public static readonly Color StatusWarn = Color.FromArgb(234, 179, 8);      // #EAB308
    public static readonly Color StatusWarnBg = Color.FromArgb(36, 30, 14);     // #241E0E
    public static readonly Color StatusDanger = Color.FromArgb(239, 68, 68);    // #EF4444
    public static readonly Color StatusDangerBg = Color.FromArgb(38, 18, 20);   // #261214

    // Typography Colors
    public static readonly Color TextPrimary = Color.FromArgb(244, 244, 245);   // #F4F4F5
    public static readonly Color TextSecondary = Color.FromArgb(161, 161, 170); // #A1A1AA
    public static readonly Color TextMuted = Color.FromArgb(110, 110, 120);     // #6E6E78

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

            int borderColor = BorderSubtle.R | (BorderSubtle.G << 8) | (BorderSubtle.B << 16);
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
