using System;

namespace ZaxLet;

/// <summary>Computes 6 logarithmic-frequency band levels (0..1, dB scale) from a mono PCM frame for the pill mini visualizer.</summary>
public static class AudioViz
{
    public const int Bands = 6;
    const double MinDb = -60.0, MaxDb = -8.0;

    static readonly (double Lo, double Hi)[] Ranges =
    {
        (60, 150),
        (150, 350),
        (350, 750),
        (750, 1600),
        (1600, 4000),
        (4000, 12000),
    };

    static readonly float[] Hann1024 = Dsp.Hann(1024);

    /// <summary>Pure static band energy calculation: returns 0..1 height per band (zero frame returns all 0).</summary>
    public static float[] BandLevels(float[] frame, int sampleRate)
    {
        var outLevels = new float[Bands];
        if (frame == null || frame.Length < 16 || sampleRate <= 0) return outLevels;

        int n = 1;
        while ((n << 1) <= frame.Length) n <<= 1;
        var win = n == 1024 ? Hann1024 : Dsp.Hann(n);
        var buf = frame;
        if (n != frame.Length)
        {
            buf = new float[n];
            Array.Copy(frame, buf, n);
        }

        var power = Dsp.Power(buf, win);
        var sums = new double[Bands];
        double hzPerBin = (double)sampleRate / n;
        for (int k = 1; k < power.Length; k++)
        {
            double f = k * hzPerBin;
            if (f < Ranges[0].Lo || f > Ranges[Bands - 1].Hi) continue;
            for (int b = 0; b < Bands; b++)
            {
                if (f >= Ranges[b].Lo && (b == Bands - 1 ? f <= Ranges[b].Hi : f < Ranges[b].Hi))
                {
                    sums[b] += power[k];
                    break;
                }
            }
        }

        double norm = (double)n * n;
        for (int b = 0; b < Bands; b++)
        {
            if (sums[b] <= 1e-18) continue;
            double db = 10.0 * Math.Log10(sums[b] / norm);
            outLevels[b] = (float)Math.Clamp((db - MinDb) / (MaxDb - MinDb), 0.0, 1.0);
        }
        return outLevels;
    }

    /// <summary>Fast-attack, slow-decay smoothing toward <paramref name="target"/> levels.</summary>
    public static void Smooth(float[] current, float[] target, float attack = 0.55f, float decay = 0.15f)
    {
        int len = Math.Min(current.Length, target.Length);
        for (int i = 0; i < len; i++)
        {
            float c = current[i], t = target[i];
            float k = t > c ? attack : decay;
            float next = c + (t - c) * k;
            current[i] = next < 0.002f && t == 0f ? 0f : Math.Clamp(next, 0f, 1f);
        }
    }
}
