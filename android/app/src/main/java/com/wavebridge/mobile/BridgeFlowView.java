package com.wavebridge.mobile;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.DashPathEffect;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.RectF;
import android.text.TextPaint;
import android.text.TextUtils;
import android.util.AttributeSet;
import android.view.View;

/**
 * Synchronized visual bridge strip matching WaveBridge Desktop's BridgeFlowView:
 * [Phone endpoint] ----(animated directional pulses)----> [PC endpoint].
 */
public class BridgeFlowView extends View {
    private final Paint wellPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint wellBorderPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint pillFillPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint pillBorderPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint iconPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final TextPaint textPaint = new TextPaint(Paint.ANTI_ALIAS_FLAG);
    private final Paint railPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint arrowPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint dotPaint = new Paint(Paint.ANTI_ALIAS_FLAG);

    private final RectF wellRect = new RectF();
    private final RectF phoneRect = new RectF();
    private final RectF pcRect = new RectF();
    private final RectF iconRect = new RectF();
    private final Path arrowPath = new Path();

    private DashPathEffect idleDash;
    private float density;
    private float scaledDensity;

    private String mode = StreamService.MODE_PHONE_TO_PC;
    private boolean connected;
    private boolean warning;
    private boolean connecting;
    private String phoneLabel = "本机";
    private String pcLabel = "电脑端";
    private float phase = 0f;

    public BridgeFlowView(Context context) {
        super(context);
        init(context);
    }

    public BridgeFlowView(Context context, AttributeSet attrs) {
        super(context, attrs);
        init(context);
    }

    public BridgeFlowView(Context context, AttributeSet attrs, int defStyleAttr) {
        super(context, attrs, defStyleAttr);
        init(context);
    }

    private void init(Context context) {
        density = context.getResources().getDisplayMetrics().density;
        scaledDensity = context.getResources().getDisplayMetrics().scaledDensity;

        wellPaint.setColor(Color.rgb(13, 13, 15));
        wellBorderPaint.setStyle(Paint.Style.STROKE);
        wellBorderPaint.setColor(Color.rgb(29, 29, 33));
        wellBorderPaint.setStrokeWidth(density);

        pillBorderPaint.setStyle(Paint.Style.STROKE);
        pillBorderPaint.setStrokeWidth(density);

        iconPaint.setStyle(Paint.Style.STROKE);
        iconPaint.setStrokeCap(Paint.Cap.ROUND);
        iconPaint.setStrokeJoin(Paint.Join.ROUND);

        textPaint.setTextSize(11.5f * scaledDensity);

        railPaint.setStyle(Paint.Style.STROKE);
        railPaint.setStrokeCap(Paint.Cap.ROUND);
        railPaint.setStrokeWidth(1.4f * density);

        arrowPaint.setStyle(Paint.Style.STROKE);
        arrowPaint.setStrokeCap(Paint.Cap.ROUND);
        arrowPaint.setStrokeJoin(Paint.Join.ROUND);
        arrowPaint.setStrokeWidth(1.5f * density);

        idleDash = new DashPathEffect(new float[]{2.5f * density, 3.2f * density}, 0f);
    }

    public void updateState(String mode, boolean connected, boolean connecting, boolean warning,
                            String phoneLabel, String pcLabel) {
        String safeMode = mode != null ? mode : StreamService.MODE_PHONE_TO_PC;
        String safePhone = (phoneLabel != null && !phoneLabel.trim().isEmpty()) ? phoneLabel.trim() : "本机";
        String safePc = (pcLabel != null && !pcLabel.trim().isEmpty()) ? pcLabel.trim() : "电脑端";

        boolean changed = !safeMode.equals(this.mode)
                || this.connected != connected
                || this.connecting != connecting
                || this.warning != warning
                || !safePhone.equals(this.phoneLabel)
                || !safePc.equals(this.pcLabel);

        this.mode = safeMode;
        this.connected = connected;
        this.connecting = connecting;
        this.warning = warning;
        this.phoneLabel = safePhone;
        this.pcLabel = safePc;

        if (changed) invalidate();
    }

    public void advanceAnimation(float delta) {
        if (!connected && !connecting) return;
        phase = (phase + delta) % 1.0f;
        invalidate();
    }

    @Override
    protected void onSizeChanged(int w, int h, int oldw, int oldh) {
        super.onSizeChanged(w, h, oldw, oldh);
        float half = density * 0.5f;
        wellRect.set(half, half, w - half, h - half);
    }

    @Override
    protected void onDraw(Canvas canvas) {
        float w = getWidth();
        float h = getHeight();
        if (w <= 0 || h <= 0) return;

        float outerR = 8f * density;
        canvas.drawRoundRect(wellRect, outerR, outerR, wellPaint);
        canvas.drawRoundRect(wellRect, outerR, outerR, wellBorderPaint);

        float pad = 5f * density;
        float pillH = h - pad * 2f;
        float pillW = Math.max(96f * density, Math.min(132f * density, (w - pad * 2f) * 0.36f));

        phoneRect.set(pad, pad, pad + pillW, pad + pillH);
        pcRect.set(w - pad - pillW, pad, w - pad, pad + pillH);

        boolean isPull = StreamService.MODE_PC_TO_PHONE.equals(mode);
        boolean isPush = StreamService.MODE_PHONE_TO_PC.equals(mode);

        drawEndpointPill(canvas, phoneRect, true, phoneLabel, true, connected && !isPull);
        drawEndpointPill(canvas, pcRect, false, pcLabel, connected || !pcLabel.equals("电脑端"), connected && !isPush);

        float trackX1 = phoneRect.right + 8f * density;
        float trackX2 = pcRect.left - 8f * density;
        if (trackX2 - trackX1 > 16f * density) {
            drawBridgeTrack(canvas, trackX1, trackX2, h * 0.5f);
        }
    }

    private void drawEndpointPill(Canvas canvas, RectF rect, boolean isPhone, String label,
                                  boolean active, boolean highlightSource) {
        float r = 6f * density;
        pillFillPaint.setColor(active ? Color.rgb(26, 26, 30) : Color.rgb(18, 18, 21));
        pillBorderPaint.setColor(highlightSource ? Color.rgb(58, 58, 66) : Color.rgb(36, 36, 40));
        canvas.drawRoundRect(rect, r, r, pillFillPaint);
        canvas.drawRoundRect(rect, r, r, pillBorderPaint);

        float iconSz = 13f * density;
        float iconX = rect.left + 8f * density;
        float iconY = rect.top + (rect.height() - iconSz) * 0.5f;
        iconPaint.setColor(highlightSource ? Color.rgb(244, 244, 245) : Color.rgb(161, 161, 170));
        iconPaint.setStrokeWidth(1.35f * density);

        if (isPhone) {
            iconRect.set(iconX + iconSz * 0.22f, iconY + iconSz * 0.08f,
                    iconX + iconSz * 0.78f, iconY + iconSz * 0.92f);
            canvas.drawRoundRect(iconRect, 1.8f * density, 1.8f * density, iconPaint);
            float cx = iconX + iconSz * 0.5f;
            float lineY = iconY + iconSz * 0.78f;
            canvas.drawLine(cx - iconSz * 0.1f, lineY, cx + iconSz * 0.1f, lineY, iconPaint);
        } else {
            iconRect.set(iconX + iconSz * 0.12f, iconY + iconSz * 0.16f,
                    iconX + iconSz * 0.88f, iconY + iconSz * 0.68f);
            canvas.drawRoundRect(iconRect, 1.5f * density, 1.5f * density, iconPaint);
            float baseY = iconY + iconSz * 0.83f;
            canvas.drawLine(iconX + iconSz * 0.05f, baseY, iconX + iconSz * 0.95f, baseY, iconPaint);
        }

        float textX = iconX + iconSz + 5.5f * density;
        float maxW = Math.max(8f, rect.right - textX - 6f * density);
        textPaint.setColor(active ? Color.rgb(244, 244, 245) : Color.rgb(110, 110, 120));
        CharSequence ellipsized = TextUtils.ellipsize(label, textPaint, maxW, TextUtils.TruncateAt.END);
        Paint.FontMetrics fm = textPaint.getFontMetrics();
        float textY = rect.centerY() - (fm.ascent + fm.descent) * 0.5f;
        canvas.drawText(ellipsized, 0, ellipsized.length(), textX, textY, textPaint);
    }

    private void drawBridgeTrack(Canvas canvas, float x1, float x2, float cy) {
        int accent;
        if (connected) {
            accent = warning ? Color.rgb(234, 179, 8) : Color.rgb(34, 197, 94);
        } else if (connecting) {
            accent = Color.rgb(234, 179, 8);
        } else {
            accent = Color.rgb(110, 110, 120);
        }

        boolean animate = connected || connecting;
        int railColor = animate
                ? Color.argb(72, Color.red(accent), Color.green(accent), Color.blue(accent))
                : Color.rgb(52, 52, 60);

        if (StreamService.MODE_BIDIRECTIONAL.equals(mode)) {
            float dy = 5.5f * density;
            drawLane(canvas, x1, x2, cy - dy, true, railColor, accent, animate);
            drawLane(canvas, x1, x2, cy + dy, false, railColor, accent, animate);
        } else {
            boolean forward = !StreamService.MODE_PC_TO_PHONE.equals(mode);
            drawLane(canvas, x1, x2, cy, forward, railColor, accent, animate);
        }
    }

    private void drawLane(Canvas canvas, float x1, float x2, float y, boolean forward,
                          int railColor, int accent, boolean animate) {
        railPaint.setColor(railColor);
        railPaint.setPathEffect(animate ? null : idleDash);
        canvas.drawLine(x1, y, x2, y, railPaint);

        float arrowSz = 3.8f * density;
        arrowPaint.setColor(animate ? accent : Color.rgb(161, 161, 170));
        arrowPath.reset();
        if (forward) {
            arrowPath.moveTo(x2 - arrowSz, y - arrowSz);
            arrowPath.lineTo(x2, y);
            arrowPath.lineTo(x2 - arrowSz, y + arrowSz);
        } else {
            arrowPath.moveTo(x1 + arrowSz, y - arrowSz);
            arrowPath.lineTo(x1, y);
            arrowPath.lineTo(x1 + arrowSz, y + arrowSz);
        }
        canvas.drawPath(arrowPath, arrowPaint);

        if (animate) {
            float span = Math.max(4f, x2 - x1 - 4f * density);
            float r = 2.2f * density;
            for (int k = 0; k < 2; k++) {
                float p = (phase + k * 0.5f) % 1.0f;
                float t = forward ? p : (1.0f - p);
                float px = x1 + 2f * density + span * t;
                float alphaScale = (float) Math.sin(p * Math.PI);
                int alpha = Math.max(20, Math.min(235, (int) (235 * alphaScale)));
                dotPaint.setColor(Color.argb(alpha, Color.red(accent), Color.green(accent), Color.blue(accent)));
                canvas.drawCircle(px, y, r, dotPaint);
            }
        }
    }
}
