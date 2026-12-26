package com.wavebridge.mobile;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.DashPathEffect;
import android.graphics.LinearGradient;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.RectF;
import android.graphics.Shader;
import android.text.TextPaint;
import android.text.TextUtils;
import android.util.AttributeSet;
import android.view.View;

/**
 * Floating machined endpoint bridge strip matching WaveBridge Desktop's Obsidian Studio BridgeFlowView:
 * [Phone endpoint chip] ===(luminous cyan-emerald signal bus)===> [PC endpoint chip].
 */
public class BridgeFlowView extends View {
    private final Paint pillFillPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint pillBorderPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint iconPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final TextPaint textPaint = new TextPaint(Paint.ANTI_ALIAS_FLAG);
    private final Paint railPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint arrowPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint glowPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint dotPaint = new Paint(Paint.ANTI_ALIAS_FLAG);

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

        pillBorderPaint.setStyle(Paint.Style.STROKE);
        pillBorderPaint.setStrokeWidth(density);

        iconPaint.setStyle(Paint.Style.STROKE);
        iconPaint.setStrokeCap(Paint.Cap.ROUND);
        iconPaint.setStrokeJoin(Paint.Join.ROUND);

        textPaint.setTextSize(11.5f * scaledDensity);

        railPaint.setStyle(Paint.Style.STROKE);
        railPaint.setStrokeCap(Paint.Cap.ROUND);
        railPaint.setStrokeWidth(1.6f * density);

        arrowPaint.setStyle(Paint.Style.STROKE);
        arrowPaint.setStrokeCap(Paint.Cap.ROUND);
        arrowPaint.setStrokeJoin(Paint.Join.ROUND);
        arrowPaint.setStrokeWidth(1.6f * density);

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
    protected void onDraw(Canvas canvas) {
        float w = getWidth();
        float h = getHeight();
        if (w <= 0 || h <= 0) return;

        float padY = 2f * density;
        float pillH = h - padY * 2f;
        float pillW = Math.max(102f * density, Math.min(144f * density, w * 0.37f));

        phoneRect.set(density * 0.5f, padY, pillW, padY + pillH);
        pcRect.set(w - pillW, padY, w - density * 0.5f, padY + pillH);

        boolean isPull = StreamService.MODE_PC_TO_PHONE.equals(mode);
        boolean isPush = StreamService.MODE_PHONE_TO_PC.equals(mode);

        drawEndpointPill(canvas, phoneRect, true, phoneLabel, true, connected && !isPull);
        drawEndpointPill(canvas, pcRect, false, pcLabel, connected || !pcLabel.equals("电脑端"), connected && !isPush);

        float trackX1 = phoneRect.right + 10f * density;
        float trackX2 = pcRect.left - 10f * density;
        if (trackX2 - trackX1 > 16f * density) {
            drawBridgeTrack(canvas, trackX1, trackX2, h * 0.5f);
        }
    }

    private void drawEndpointPill(Canvas canvas, RectF rect, boolean isPhone, String label,
                                  boolean active, boolean highlightSource) {
        float r = 9f * density;
        pillFillPaint.setShader(new LinearGradient(
                rect.left, rect.top, rect.left, rect.bottom,
                active ? Color.rgb(31, 38, 54) : Color.rgb(20, 24, 34),
                active ? Color.rgb(24, 30, 43) : Color.rgb(16, 20, 28),
                Shader.TileMode.CLAMP));
        pillBorderPaint.setColor(highlightSource
                ? Color.argb(105, 56, 189, 248)
                : Color.argb(34, 255, 255, 255));
        canvas.drawRoundRect(rect, r, r, pillFillPaint);
        canvas.drawRoundRect(rect, r, r, pillBorderPaint);

        float iconSz = 13f * density;
        float iconX = rect.left + 9f * density;
        float iconY = rect.top + (rect.height() - iconSz) * 0.5f;
        iconPaint.setColor(highlightSource
                ? Color.rgb(56, 189, 248)
                : (active ? Color.rgb(148, 163, 184) : Color.rgb(100, 116, 139)));
        iconPaint.setStrokeWidth(1.4f * density);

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

        float textX = iconX + iconSz + 6f * density;
        float maxW = Math.max(8f, rect.right - textX - 8f * density);
        textPaint.setColor(active ? Color.rgb(241, 245, 249) : Color.rgb(100, 116, 139));
        CharSequence ellipsized = TextUtils.ellipsize(label, textPaint, maxW, TextUtils.TruncateAt.END);
        Paint.FontMetrics fm = textPaint.getFontMetrics();
        float textY = rect.centerY() - (fm.ascent + fm.descent) * 0.5f;
        canvas.drawText(ellipsized, 0, ellipsized.length(), textX, textY, textPaint);
    }

    private void drawBridgeTrack(Canvas canvas, float x1, float x2, float cy) {
        int startColor;
        int endColor;
        if (connected) {
            startColor = warning ? Color.rgb(251, 191, 36) : Color.rgb(56, 189, 248);
            endColor = warning ? Color.rgb(251, 191, 36) : Color.rgb(52, 211, 153);
        } else if (connecting) {
            startColor = Color.rgb(251, 191, 36);
            endColor = Color.rgb(251, 191, 36);
        } else {
            startColor = Color.rgb(100, 116, 139);
            endColor = Color.rgb(100, 116, 139);
        }

        boolean animate = connected || connecting;

        if (StreamService.MODE_BIDIRECTIONAL.equals(mode)) {
            float dy = 6.2f * density;
            drawLane(canvas, x1, x2, cy - dy, true, startColor, endColor, animate);
            drawLane(canvas, x1, x2, cy + dy, false, endColor, startColor, animate);
        } else {
            boolean forward = !StreamService.MODE_PC_TO_PHONE.equals(mode);
            drawLane(canvas, x1, x2, cy, forward, startColor, endColor, animate);
        }
    }

    private void drawLane(Canvas canvas, float x1, float x2, float y, boolean forward,
                          int startColor, int endColor, boolean animate) {
        if (animate) {
            railPaint.setShader(new LinearGradient(
                    x1, y, x2, y,
                    Color.argb(95, Color.red(startColor), Color.green(startColor), Color.blue(startColor)),
                    Color.argb(140, Color.red(endColor), Color.green(endColor), Color.blue(endColor)),
                    Shader.TileMode.CLAMP));
            railPaint.setPathEffect(null);
        } else {
            railPaint.setShader(null);
            railPaint.setColor(Color.argb(66, 100, 116, 139));
            railPaint.setPathEffect(idleDash);
        }
        canvas.drawLine(x1, y, x2, y, railPaint);

        float arrowSz = 3.9f * density;
        arrowPaint.setColor(animate ? (forward ? endColor : startColor) : Color.rgb(100, 116, 139));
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
            float coreR = 2.3f * density;
            float glowR = 5.2f * density;
            for (int k = 0; k < 2; k++) {
                float p = (phase + k * 0.5f) % 1.0f;
                float t = forward ? p : (1.0f - p);
                float px = x1 + 2f * density + span * t;
                float alphaScale = (float) Math.sin(p * Math.PI);
                int coreAlpha = Math.max(20, Math.min(245, (int) (245 * alphaScale)));
                int glowAlpha = Math.max(0, Math.min(78, (int) (78 * alphaScale)));

                int rc = (int) (Color.red(startColor) + (Color.red(endColor) - Color.red(startColor)) * t);
                int gc = (int) (Color.green(startColor) + (Color.green(endColor) - Color.green(startColor)) * t);
                int bc = (int) (Color.blue(startColor) + (Color.blue(endColor) - Color.blue(startColor)) * t);

                glowPaint.setColor(Color.argb(glowAlpha, rc, gc, bc));
                canvas.drawCircle(px, y, glowR, glowPaint);

                dotPaint.setColor(Color.argb(coreAlpha,
                        Math.min(255, rc + 40),
                        Math.min(255, gc + 40),
                        Math.min(255, bc + 40)));
                canvas.drawCircle(px, y, coreR, dotPaint);
            }
        }
    }
}
