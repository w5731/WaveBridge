package com.wavebridge.mobile;

import android.os.SystemClock;

/**
 * Real-time 24-band log-frequency analyzer (1024-point FFT, 50% overlap) with automatic gain, matching
 * the desktop analyzer: quiet sources still draw a lively waveform while true silence stays flat.
 * push() is called from audio threads, copyLevels() from the UI thread.
 */
public final class SpectrumAnalyzer {
    public static final int BANDS = 24;
    private static final int FFT_SIZE = 1024;
    private static final float RANGE_DB = 48f;
    private static final float MIN_REF_DB = -30f;
    private static final float REF_DECAY_DB_PER_FRAME = 0.05f;
    private static final float MIN_HZ = 50f;
    private static final float MAX_HZ = 16000f;

    private final float[] window = new float[FFT_SIZE];
    private final float[] frame = new float[FFT_SIZE];
    private final float[] re = new float[FFT_SIZE];
    private final float[] im = new float[FFT_SIZE];
    private final float[] bandDb = new float[BANDS];
    private final float[] bandTilt = new float[BANDS];
    private final int[] bandEdge = new int[BANDS + 1];
    private final float[] levels = new float[BANDS];

    private int sampleRate;
    private int filled;
    private float refDb = MIN_REF_DB;
    private long lastPushMs;

    public SpectrumAnalyzer() {
        for (int i = 0; i < FFT_SIZE; i++) {
            window[i] = (float) (0.5 - 0.5 * Math.cos(2.0 * Math.PI * i / (FFT_SIZE - 1)));
        }
    }

    public synchronized void reset() {
        filled = 0;
        refDb = MIN_REF_DB;
        lastPushMs = 0L;
        java.util.Arrays.fill(levels, 0f);
    }

    /** Pushes little-endian interleaved PCM16. */
    public synchronized void push(byte[] pcm, int offset, int length, int channels, int rate) {
        int ch = Math.max(1, channels);
        if (rate != sampleRate) {
            sampleRate = rate;
            computeBandEdges();
            filled = 0;
        }
        float scale = 1f / (ch * 32768f);
        int frameBytes = ch * 2;
        int end = offset + (length / frameBytes) * frameBytes;
        for (int i = offset; i < end; i += frameBytes) {
            int sum = 0;
            for (int k = 0; k < ch; k++) {
                int p = i + k * 2;
                sum += (short) ((pcm[p] & 0xFF) | (pcm[p + 1] << 8));
            }
            frame[filled++] = sum * scale;
            if (filled == FFT_SIZE) {
                analyzeFrame();
                System.arraycopy(frame, FFT_SIZE / 2, frame, 0, FFT_SIZE / 2);
                filled = FFT_SIZE / 2;
            }
        }
        lastPushMs = SystemClock.elapsedRealtime();
    }

    /** Copies 0..1 band levels into dst, keeping the larger value already present (to merge analyzers). */
    public synchronized void mergeLevelsInto(float[] dst) {
        boolean stale = lastPushMs == 0L || SystemClock.elapsedRealtime() - lastPushMs > 150L;
        int n = Math.min(dst.length, BANDS);
        for (int i = 0; i < n; i++) {
            if (stale) levels[i] *= 0.82f;
            if (levels[i] > dst[i]) dst[i] = levels[i];
        }
    }

    private void computeBandEdges() {
        float nyquist = sampleRate / 2f;
        float hiHz = Math.min(MAX_HZ, nyquist * 0.95f);
        float binHz = (float) sampleRate / FFT_SIZE;
        int maxBin = FFT_SIZE / 2 - 1;
        int prev = 0;
        for (int b = 0; b <= BANDS; b++) {
            float hz = (float) (MIN_HZ * Math.pow(hiHz / MIN_HZ, b / (double) BANDS));
            int bin = Math.max(1, Math.min(maxBin, Math.round(hz / binHz)));
            if (b > 0 && bin <= prev) bin = Math.min(maxBin, prev + 1);
            bandEdge[b] = bin;
            prev = bin;
        }
        for (int b = 0; b < BANDS; b++) {
            double centerHz = Math.sqrt((double) bandEdge[b] * bandEdge[b + 1]) * binHz;
            // Music energy falls ~3-4.5 dB/octave; tilt so treble bars are not always flat.
            bandTilt[b] = (float) (4.0 * Math.log(Math.max(1.0, centerHz) / 500.0) / Math.log(2.0));
        }
    }

    private void analyzeFrame() {
        for (int i = 0; i < FFT_SIZE; i++) {
            re[i] = frame[i] * window[i];
            im[i] = 0f;
        }
        fft(re, im);

        // Hann coherent gain is 0.5, so a full-scale sine peaks at 1.0 with this scale.
        final float magScale = 4f / FFT_SIZE;
        float frameMax = -Float.MAX_VALUE;
        for (int b = 0; b < BANDS; b++) {
            float peak = 0f;
            for (int k = bandEdge[b]; k < bandEdge[b + 1]; k++) {
                float p = re[k] * re[k] + im[k] * im[k];
                if (p > peak) peak = p;
            }
            float db = (float) (20.0 * Math.log10(Math.sqrt(peak) * magScale + 1e-9)) + bandTilt[b];
            bandDb[b] = db;
            if (db > frameMax) frameMax = db;
        }

        refDb = Math.max(Math.max(frameMax, refDb - REF_DECAY_DB_PER_FRAME), MIN_REF_DB);
        float floorDb = refDb - RANGE_DB;
        for (int b = 0; b < BANDS; b++) {
            float target = Math.max(0f, Math.min(1f, (bandDb[b] - floorDb) / RANGE_DB));
            target *= target; // expand so quiet bands stay low and peaks stand out
            float cur = levels[b];
            levels[b] = target > cur ? cur * 0.35f + target * 0.65f : cur * 0.86f + target * 0.14f;
        }
    }

    private static void fft(float[] re, float[] im) {
        int n = re.length;
        for (int i = 1, j = 0; i < n; i++) {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) {
                float t = re[i]; re[i] = re[j]; re[j] = t;
                t = im[i]; im[i] = im[j]; im[j] = t;
            }
        }
        for (int len = 2; len <= n; len <<= 1) {
            double ang = -2.0 * Math.PI / len;
            float wRe = (float) Math.cos(ang), wIm = (float) Math.sin(ang);
            for (int i = 0; i < n; i += len) {
                float cRe = 1f, cIm = 0f;
                for (int k = 0; k < len / 2; k++) {
                    int a = i + k, b = a + len / 2;
                    float tRe = re[b] * cRe - im[b] * cIm;
                    float tIm = re[b] * cIm + im[b] * cRe;
                    re[b] = re[a] - tRe;
                    im[b] = im[a] - tIm;
                    re[a] += tRe;
                    im[a] += tIm;
                    float nRe = cRe * wRe - cIm * wIm;
                    cIm = cRe * wIm + cIm * wRe;
                    cRe = nRe;
                }
            }
        }
    }
}
