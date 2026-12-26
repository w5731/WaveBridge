using System.Diagnostics;

namespace WaveBridge;

/// <summary>
/// Real-time 24-band log-frequency analyzer (1024-point FFT, 50% overlap) with automatic gain,
/// so quiet sources (e.g. a player at -30 dBFS) still draw a lively waveform while true silence
/// stays flat. Push is called from audio threads, CopyLevels from the UI / network ticker.
/// </summary>
public sealed class SpectrumAnalyzer
{
    public const int Bands = 24;
    private const int FftSize = 1024;
    private const float RangeDb = 48f;
    private const float MinRefDb = -30f;
    private const float RefDecayDbPerFrame = 0.05f;
    private const float MinHz = 50f;
    private const float MaxHz = 16000f;

    private readonly object _lock = new();
    private readonly float[] _window = new float[FftSize];
    private readonly float[] _frame = new float[FftSize];
    private readonly float[] _re = new float[FftSize];
    private readonly float[] _im = new float[FftSize];
    private readonly float[] _bandDb = new float[Bands];
    private readonly float[] _bandTilt = new float[Bands];
    private readonly int[] _bandEdge = new int[Bands + 1];
    private readonly float[] _levels = new float[Bands];

    private int _sampleRate;
    private int _filled;
    private float _refDb = MinRefDb;
    private long _lastPushTs;

    public SpectrumAnalyzer()
    {
        for (int i = 0; i < FftSize; i++)
        {
            _window[i] = 0.5f - 0.5f * MathF.Cos(2f * MathF.PI * i / (FftSize - 1));
        }
    }

    public void Reset()
    {
        lock (_lock)
        {
            _filled = 0;
            _refDb = MinRefDb;
            _lastPushTs = 0;
            Array.Clear(_levels);
        }
    }

    public void Push(ReadOnlySpan<short> interleaved, int channels, int sampleRate)
    {
        int ch = Math.Max(1, channels);
        float scale = 1f / (ch * 32768f);
        lock (_lock)
        {
            if (sampleRate != _sampleRate)
            {
                _sampleRate = sampleRate;
                ComputeBandEdges();
                _filled = 0;
            }

            for (int i = 0; i + ch <= interleaved.Length; i += ch)
            {
                int sum = 0;
                for (int k = 0; k < ch; k++) sum += interleaved[i + k];
                _frame[_filled++] = sum * scale;

                if (_filled == FftSize)
                {
                    AnalyzeFrame();
                    Array.Copy(_frame, FftSize / 2, _frame, 0, FftSize / 2);
                    _filled = FftSize / 2;
                }
            }
            _lastPushTs = Stopwatch.GetTimestamp();
        }
    }

    /// <summary>Copies the current 0..1 band levels; levels fall back to zero when no audio arrives.</summary>
    public void CopyLevels(Span<float> destination)
    {
        int n = Math.Min(destination.Length, Bands);
        lock (_lock)
        {
            bool stale = _lastPushTs == 0 || Stopwatch.GetElapsedTime(_lastPushTs).TotalMilliseconds > 150;
            for (int i = 0; i < n; i++)
            {
                if (stale) _levels[i] *= 0.82f;
                destination[i] = _levels[i];
            }
        }
    }

    private void ComputeBandEdges()
    {
        float nyquist = _sampleRate / 2f;
        float hiHz = MathF.Min(MaxHz, nyquist * 0.95f);
        float binHz = (float)_sampleRate / FftSize;
        int maxBin = FftSize / 2 - 1;

        int prev = 0;
        for (int b = 0; b <= Bands; b++)
        {
            float hz = MinHz * MathF.Pow(hiHz / MinHz, b / (float)Bands);
            int bin = Math.Clamp((int)MathF.Round(hz / binHz), 1, maxBin);
            if (b > 0 && bin <= prev) bin = Math.Min(maxBin, prev + 1);
            _bandEdge[b] = bin;
            prev = bin;
        }

        for (int b = 0; b < Bands; b++)
        {
            float centerHz = MathF.Sqrt(_bandEdge[b] * (float)_bandEdge[b + 1]) * binHz;
            // Music energy falls ~3-4.5 dB/octave; tilt so treble bars are not always flat.
            _bandTilt[b] = 4f * MathF.Log2(MathF.Max(1f, centerHz) / 500f);
        }
    }

    private void AnalyzeFrame()
    {
        for (int i = 0; i < FftSize; i++)
        {
            _re[i] = _frame[i] * _window[i];
            _im[i] = 0f;
        }
        Fft(_re, _im);

        // Hann coherent gain is 0.5, so a full-scale sine peaks at 1.0 with this scale.
        const float magScale = 4f / FftSize;
        float frameMax = float.MinValue;
        for (int b = 0; b < Bands; b++)
        {
            float peak = 0f;
            for (int k = _bandEdge[b]; k < _bandEdge[b + 1]; k++)
            {
                float p = _re[k] * _re[k] + _im[k] * _im[k];
                if (p > peak) peak = p;
            }
            float db = 20f * MathF.Log10(MathF.Sqrt(peak) * magScale + 1e-9f) + _bandTilt[b];
            _bandDb[b] = db;
            if (db > frameMax) frameMax = db;
        }

        _refDb = MathF.Max(MathF.Max(frameMax, _refDb - RefDecayDbPerFrame), MinRefDb);
        float floorDb = _refDb - RangeDb;

        for (int b = 0; b < Bands; b++)
        {
            float target = Math.Clamp((_bandDb[b] - floorDb) / RangeDb, 0f, 1f);
            target *= target; // expand so quiet bands stay low and peaks stand out
            float cur = _levels[b];
            _levels[b] = target > cur ? cur * 0.35f + target * 0.65f : cur * 0.86f + target * 0.14f;
        }
    }

    private static void Fft(float[] re, float[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        for (int len = 2; len <= n; len <<= 1)
        {
            float ang = -2f * MathF.PI / len;
            float wRe = MathF.Cos(ang), wIm = MathF.Sin(ang);
            for (int i = 0; i < n; i += len)
            {
                float cRe = 1f, cIm = 0f;
                for (int k = 0; k < len / 2; k++)
                {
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
