package com.wavebridge.mobile;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.LinearGradient;
import android.graphics.Paint;
import android.graphics.RectF;
import android.graphics.Shader;
import android.util.AttributeSet;
import android.view.View;

/**
 * Obsidian Studio OLED signal meter with cyan-to-teal frequency spectrum,
 * soft acoustic bar glow, and peak-hold micro-caps matching Desktop SpectrumVisualizer.
 */
public class WaveVisualizerView extends View {
    private static final int BAR_COUNT = SpectrumAnalyzer.BANDS;

    private static final int ACCENT_R1 = 56, ACCENT_G1 = 189, ACCENT_B1 = 248;  // #38BDF8
    private static final int ACCENT_R2 = 45, ACCENT_G2 = 212, ACCENT_B2 = 191;  // #2DD4BF

    private final float[] barLevels = new float[BAR_COUNT];
    private final float[] peakLevels = new float[BAR_COUNT];
    private final Paint bgPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint borderPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint glowPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint barPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint peakPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint idlePaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint linePaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint tickPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final RectF bgRect = new RectF();
    private final RectF barRect = new RectF();
    private final RectF glowRect = new RectF();

    private boolean active;
    private float density;

    public WaveVisualizerView(Context context) {
        super(context);
        init(context);
    }

    public WaveVisualizerView(Context context, AttributeSet attrs) {
        super(context, attrs);
        init(context);
    }

    public WaveVisualizerView(Context context, AttributeSet attrs, int defStyleAttr) {
        super(context, attrs, defStyleAttr);
        init(context);
    }

    private void init(Context context) {
        density = context.getResources().getDisplayMetrics().density;
        borderPaint.setStyle(Paint.Style.STROKE);
        borderPaint.setColor(Color.rgb(28, 35, 49));
        borderPaint.setStrokeWidth(density);
        peakPaint.setColor(Color.argb(210, 224, 242, 254));
        idlePaint.setColor(Color.argb(56, 100, 116, 139));
        linePaint.setColor(Color.argb(30, 148, 163, 184));
        linePaint.setStrokeWidth(density);
        tickPaint.setColor(Color.argb(26, 148, 163, 184));
        tickPaint.setStrokeWidth(density);
    }

    @Override
    protected void onSizeChanged(int w, int h, int oldw, int oldh) {
        super.onSizeChanged(w, h, oldw, oldh);
        float half = density * 0.5f;
        bgRect.set(half, half, w - half, h - half);
        bgPaint.setShader(new LinearGradient(
                0f, 0f, 0f, h,
                Color.rgb(9, 12, 18),
                Color.rgb(13, 17, 25),
                Shader.TileMode.CLAMP));
    }

    /** @param levels 0..1 band levels, or null when idle. */
    public void updateLevels(boolean isActive, float[] levels) {
        this.active = isActive;
        for (int i = 0; i < BAR_COUNT; i++) {
            float target = (isActive && levels != null && i < levels.length) ? levels[i] : 0f;
            float cur = barLevels[i];
            float next = target > cur ? (cur * 0.28f + target * 0.72f) : (cur * 0.76f + target * 0.24f);
            barLevels[i] = next;
            if (isActive) {
                peakLevels[i] = next >= peakLevels[i] ? next : Math.max(next, peakLevels[i] - 0.018f);
            } else {
                peakLevels[i] *= 0.82f;
            }
        }
        invalidate();
    }

    @Override
    protected void onDraw(Canvas canvas) {
        float w = getWidth();
        float h = getHeight();
        if (w <= 0 || h <= 0) return;

        float bgRadius = 10f * density;
        canvas.drawRoundRect(bgRect, bgRadius, bgRadius, bgPaint);
        canvas.drawRoundRect(bgRect, bgRadius, bgRadius, borderPaint);

        float padX = 15f * density;
        float padY = 10f * density;
        float usableW = Math.max(1f, w - padX * 2f);
        float usableH = Math.max(1f, h - padY * 2f);
        float cy = h * 0.5f;

        canvas.drawLine(padX, cy, w - padX, cy, linePaint);
        for (int t = 0; t <= 4; t++) {
            float tx = padX + usableW * (t / 4f);
            canvas.drawLine(tx, 4f * density, tx, 6.5f * density, tickPaint);
            canvas.drawLine(tx, h - 6.5f * density, tx, h - 4f * density, tickPaint);
        }

        float slotW = usableW / BAR_COUNT;
        float barW = Math.max(2.4f * density, Math.min(4.4f * density, slotW * 0.40f));
        float r = barW * 0.5f;
        float capH = Math.max(1.8f * density, barW * 0.50f);

        for (int i = 0; i < BAR_COUNT; i++) {
            float frac = i / (float) (BAR_COUNT - 1);
            float centerWeight = 1f - Math.abs(frac - 0.5f) * 0.7f;
            float lvl = active ? Math.max(0.055f, Math.min(1.0f, barLevels[i])) : (0.06f + 0.03f * centerWeight);
            float bh = Math.max(3.4f * density, usableH * lvl);
            float bx = padX + i * slotW + (slotW - barW) * 0.5f;
            float by = cy - bh * 0.5f;
            barRect.set(bx, by, bx + barW, by + bh);

            if (active && barLevels[i] > 0.045f) {
                if (lvl > 0.16f) {
                    int glowA = Math.max(10, Math.min(48, (int) (lvl * 48f)));
                    glowPaint.setColor(Color.argb(glowA, ACCENT_R1, ACCENT_G1, ACCENT_B1));
                    glowRect.set(bx - 1.8f * density, by - 1.5f * density,
                            bx + barW + 1.8f * density, by + bh + 1.5f * density);
                    float gr = (barW + 3.6f * density) * 0.5f;
                    canvas.drawRoundRect(glowRect, gr, gr, glowPaint);
                }

                int rc = (int) (ACCENT_R1 + (ACCENT_R2 - ACCENT_R1) * frac);
                int gc = (int) (ACCENT_G1 + (ACCENT_G2 - ACCENT_G1) * frac);
                int bc = (int) (ACCENT_B1 + (ACCENT_B2 - ACCENT_B1) * frac);
                int alpha = Math.max(165, Math.min(255, (int) (165 + lvl * 90)));
                barPaint.setColor(Color.argb(alpha, rc, gc, bc));
                canvas.drawRoundRect(barRect, r, r, barPaint);

                float pk = peakLevels[i];
                if (pk > lvl + 0.04f && pk > 0.13f) {
                    float ph = usableH * Math.max(0.06f, Math.min(1.0f, pk));
                    float topY = cy - ph * 0.5f - capH * 0.4f;
                    float botY = cy + ph * 0.5f - capH * 0.6f;
                    barRect.set(bx, topY, bx + barW, topY + capH);
                    canvas.drawRoundRect(barRect, capH * 0.5f, capH * 0.5f, peakPaint);
                    barRect.set(bx, botY, bx + barW, botY + capH);
                    canvas.drawRoundRect(barRect, capH * 0.5f, capH * 0.5f, peakPaint);
                }
            } else if (active) {
                barPaint.setColor(Color.argb(72, ACCENT_R1, ACCENT_G1, ACCENT_B1));
                canvas.drawRoundRect(barRect, r, r, barPaint);
            } else {
                canvas.drawRoundRect(barRect, r, r, idlePaint);
            }
        }
    }
}
