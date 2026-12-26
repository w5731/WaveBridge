package com.wavebridge.mobile;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.RectF;
import android.util.AttributeSet;
import android.view.View;

/**
 * Minimalist monochrome studio signal meter with peak-hold micro-caps,
 * matching WaveBridge Desktop's SpectrumVisualizer physics and geometry.
 */
public class WaveVisualizerView extends View {
    private static final int BAR_COUNT = SpectrumAnalyzer.BANDS;

    private final float[] barLevels = new float[BAR_COUNT];
    private final float[] peakLevels = new float[BAR_COUNT];
    private final Paint bgPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint borderPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint barPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint peakPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint idlePaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint linePaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final RectF bgRect = new RectF();
    private final RectF barRect = new RectF();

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
        bgPaint.setColor(Color.rgb(13, 13, 15));
        borderPaint.setStyle(Paint.Style.STROKE);
        borderPaint.setColor(Color.rgb(29, 29, 33));
        borderPaint.setStrokeWidth(density);
        barPaint.setColor(Color.rgb(244, 244, 245));
        peakPaint.setColor(Color.argb(145, 244, 244, 245));
        idlePaint.setColor(Color.rgb(46, 46, 52));
        linePaint.setColor(Color.rgb(26, 26, 30));
        linePaint.setStrokeWidth(density);
    }

    @Override
    protected void onSizeChanged(int w, int h, int oldw, int oldh) {
        super.onSizeChanged(w, h, oldw, oldh);
        float half = density * 0.5f;
        bgRect.set(half, half, w - half, h - half);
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

        float bgRadius = 8f * density;
        canvas.drawRoundRect(bgRect, bgRadius, bgRadius, bgPaint);
        canvas.drawRoundRect(bgRect, bgRadius, bgRadius, borderPaint);

        float padX = 14f * density;
        float padY = 9f * density;
        float usableW = Math.max(1f, w - padX * 2f);
        float usableH = Math.max(1f, h - padY * 2f);
        float cy = h * 0.5f;

        canvas.drawLine(padX, cy, w - padX, cy, linePaint);

        float slotW = usableW / BAR_COUNT;
        float barW = Math.max(2.2f * density, Math.min(4.0f * density, slotW * 0.36f));
        float r = barW * 0.5f;
        float capH = Math.max(1.8f * density, barW * 0.55f);

        for (int i = 0; i < BAR_COUNT; i++) {
            float lvl = active ? Math.max(0.06f, Math.min(1.0f, barLevels[i])) : 0.07f;
            float bh = Math.max(3.5f * density, usableH * lvl);
            float bx = padX + i * slotW + (slotW - barW) * 0.5f;
            float by = cy - bh * 0.5f;
            barRect.set(bx, by, bx + barW, by + bh);

            if (active) {
                int alpha = Math.max(145, Math.min(255, (int) (145 + lvl * 110)));
                barPaint.setColor(Color.argb(alpha, 244, 244, 245));
                canvas.drawRoundRect(barRect, r, r, barPaint);

                float pk = peakLevels[i];
                if (pk > lvl + 0.05f && pk > 0.14f) {
                    float ph = usableH * Math.max(0.06f, Math.min(1.0f, pk));
                    float topY = cy - ph * 0.5f - capH * 0.4f;
                    float botY = cy + ph * 0.5f - capH * 0.6f;
                    barRect.set(bx, topY, bx + barW, topY + capH);
                    canvas.drawRoundRect(barRect, capH * 0.5f, capH * 0.5f, peakPaint);
                    barRect.set(bx, botY, bx + barW, botY + capH);
                    canvas.drawRoundRect(barRect, capH * 0.5f, capH * 0.5f, peakPaint);
                }
            } else {
                canvas.drawRoundRect(barRect, r, r, idlePaint);
            }
        }
    }
}
