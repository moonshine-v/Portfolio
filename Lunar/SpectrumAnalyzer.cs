using System;
using System.Collections.Generic;
using System.Threading;
using NAudio.Wave;

namespace Lunar;

internal sealed class SpectrumAnalyzer
{
    public const int Bands = 24;
    private const int Fps = 20;
    private readonly float[] _levels;
    private readonly double _frameSeconds;
    private SpectrumAnalyzer(float[] levels, double frameSeconds)
    { _levels = levels; _frameSeconds = frameSeconds; }

    public float LevelAt(double seconds, int band)
    {
        if (band < 0 || band >= Bands || !double.IsFinite(seconds) || seconds < 0) return 0;
        double frame = seconds / _frameSeconds;
        if (frame >= _levels.Length / Bands) return 0;
        int start = (int)frame;
        int end = Math.Min(start + 1, _levels.Length / Bands - 1);
        float a = _levels[start * Bands + band], b = _levels[end * Bands + band];
        return a + (b - a) * (float)(frame - start);
    }

    public static SpectrumAnalyzer Read(string file, CancellationToken token)
    {
        using var reader = new AudioFileReader(file);
        int rate = reader.WaveFormat.SampleRate, channels = reader.WaveFormat.Channels;
        if (rate < 1000 || channels < 1 || channels > 32) throw new NotSupportedException("Unsupported audio format.");
        // Analyze at most 60 minutes, keeping memory bounded for long recordings.
        if (reader.TotalTime.TotalHours > 1) throw new NotSupportedException("Spectrum is available for tracks up to 60 minutes.");
        int hop = Math.Max(1, rate / Fps), n = 1;
        while (n * 2 <= hop) n *= 2;
        if (n < 32) throw new NotSupportedException("Sample rate too low.");
        double frameSeconds = (double)hop / rate;
        var input = new float[hop * channels];
        var re = new double[n]; var im = new double[n]; var hann = new double[n];
        for (int i = 0; i < n; i++) hann[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (n - 1));
        var low = new int[Bands]; var high = new int[Bands];
        double maxFreq = Math.Min(12000, rate * 0.45);
        for (int b = 0; b < Bands; b++)
        {
            double a = 45 * Math.Pow(maxFreq / 45, (double)b / Bands);
            double z = 45 * Math.Pow(maxFreq / 45, (double)(b + 1) / Bands);
            low[b] = Math.Clamp((int)Math.Floor(a * n / rate), 1, n / 2 - 1);
            high[b] = Math.Clamp((int)Math.Ceiling(z * n / rate) - 1, low[b], n / 2 - 1);
        }
        var result = new List<float>();
        int maxFrames = (int)Math.Ceiling(3600 / frameSeconds);
        for (int frame = 0; frame < maxFrames; frame++)
        {
            token.ThrowIfCancellationRequested();
            int count = 0;
            while (count < input.Length)
            {
                int got = reader.Read(input, count, input.Length - count);
                if (got <= 0) break;
                count += got;
            }
            if (count == 0) break;
            int available = count / channels;
            int offset = Math.Max(0, (Math.Min(hop, available) - n) / 2);
            for (int i = 0; i < n; i++)
            {
                double mono = 0;
                if (offset + i < available)
                    for (int c = 0; c < channels; c++) mono += input[(offset+i)*channels+c];
                re[i] = mono / channels * hann[i]; im[i] = 0;
            }
            Fft(re, im);
            for (int b = 0; b < Bands; b++)
            {
                double peak = 0;
                for (int k = low[b]; k <= high[b]; k++)
                    peak = Math.Max(peak, Math.Sqrt(re[k]*re[k] + im[k]*im[k]) * 4 / n);
                double db = 20 * Math.Log10(Math.Max(1e-9, peak));
                result.Add((float)Math.Clamp((db + 60) / 48, 0, 1));
            }
            if (count < input.Length) break;
        }
        token.ThrowIfCancellationRequested();
        return new SpectrumAnalyzer(result.ToArray(), frameSeconds);
    }

    private static void Fft(double[] re, double[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int size = 2; size <= n; size *= 2)
        {
            double angle = -2 * Math.PI / size, stepR = Math.Cos(angle), stepI = Math.Sin(angle);
            int half = size / 2;
            for (int i = 0; i < n; i += size)
            {
                double wr = 1, wi = 0;
                for (int j = 0; j < half; j++)
                {
                    int a = i+j, b = a+half;
                    double vr = re[b]*wr - im[b]*wi, vi = re[b]*wi + im[b]*wr;
                    re[b] = re[a]-vr; im[b] = im[a]-vi;
                    re[a] += vr; im[a] += vi;
                    double next = wr*stepR - wi*stepI;
                    wi = wr*stepI + wi*stepR; wr = next;
                }
            }
        }
    }
}
