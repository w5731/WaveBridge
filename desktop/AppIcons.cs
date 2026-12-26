using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;

namespace WaveBridge;

public static class AppIcons
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public static Icon LoadAppIcon()
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly()
                .GetManifestResourceStream("WaveBridge.Assets.wavebridge.ico");
            if (stream != null)
            {
                return new Icon(stream);
            }
        }
        catch { }
        return CreateTrayIcon(connected: false);
    }

    public static Icon CreateTrayIcon(bool connected)
    {
        const int sz = 32;
        using var bmp = new Bitmap(sz, sz);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);

        DrawLogoMark(g, new RectangleF(1, 1, sz - 2, sz - 2), includeBadge: true);

        if (connected)
        {
            float dot = 9f;
            float dx = sz - dot - 1f;
            float dy = sz - dot - 1f;
            using var ringBrush = new SolidBrush(Theme.BgCanvas);
            g.FillEllipse(ringBrush, dx - 1.5f, dy - 1.5f, dot + 3f, dot + 3f);
            using var dotBrush = new SolidBrush(Theme.StatusLive);
            g.FillEllipse(dotBrush, dx, dy, dot, dot);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    /// <summary>
    /// Draws the minimalist monochrome WaveBridge emblem in crisp vector quality at any DPI.
    /// </summary>
    public static void DrawLogoMark(Graphics g, RectangleF rect, bool includeBadge = true)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        if (includeBadge)
        {
            float r = rect.Width * 0.26f;
            using (var bgGrad = new LinearGradientBrush(
                new PointF(rect.X, rect.Y),
                new PointF(rect.X, rect.Bottom),
                Color.FromArgb(30, 38, 54),
                Color.FromArgb(16, 20, 30)))
            {
                Theme.FillRoundedRect(g, bgGrad, rect, r);
            }

            using var rimGrad = new LinearGradientBrush(
                new PointF(rect.X, rect.Y),
                new PointF(rect.X, rect.Bottom),
                Color.FromArgb(72, 125, 211, 252),
                Color.FromArgb(24, 56, 189, 248));
            using var rimPen = new Pen(rimGrad, 1f);
            Theme.DrawRoundedRect(g, rimPen, RectangleF.Inflate(rect, -0.5f, -0.5f), r);
        }

        float w = rect.Width;
        float h = rect.Height;
        float cx = rect.X + w * 0.5f;
        float cy = rect.Y + h * 0.405f;
        float barW = Math.Max(1.6f, w * 0.080f);

        using var barBrush = new SolidBrush(Theme.TextPrimary);
        (float xOff, float hFrac)[] bars =
        [
            (-0.27f, 0.19f),
            (-0.135f, 0.34f),
            (0.0f, 0.45f),
            (0.135f, 0.34f),
            (0.27f, 0.19f)
        ];

        foreach (var (xOff, hFrac) in bars)
        {
            float bx = cx + w * xOff - barW / 2f;
            float bh = h * hFrac;
            float by = cy - bh / 2f;
            Theme.FillRoundedRect(g, barBrush, new RectangleF(bx, by, barW, bh), barW / 2f);
        }

        float archStroke = Math.Max(1.5f, w * 0.068f);
        float x0 = rect.X + w * 0.18f;
        float x1 = rect.X + w * 0.82f;
        float yBase = rect.Y + h * 0.79f;
        float yCtrl = rect.Y + h * 0.61f;
        using var archGrad = new LinearGradientBrush(
            new PointF(x0, yBase),
            new PointF(x1, yBase),
            Theme.AccentStart,
            Theme.AccentEnd);
        using var archPen = new Pen(archGrad, archStroke)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        g.DrawBezier(
            archPen,
            new PointF(x0, yBase),
            new PointF(cx - w * 0.12f, yCtrl),
            new PointF(cx + w * 0.12f, yCtrl),
            new PointF(x1, yBase));

        g.Restore(state);
    }
}
