using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
#if WINDOWS
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Windows.AI.MachineLearning;
#endif

namespace ZaxLet;

/// <summary>Offline AI background removal via Windows ML (u2netp.onnx).</summary>
public static class BgRemove
{
    public static float[] NormalizeMask(float[] raw)
    {
        if (raw == null || raw.Length == 0) return Array.Empty<float>();
        float min = raw[0], max = raw[0];
        for (int i = 1; i < raw.Length; i++)
        {
            if (raw[i] < min) min = raw[i];
            if (raw[i] > max) max = raw[i];
        }
        var outArr = new float[raw.Length];
        float span = max - min;
        if (span <= 1e-6f) return outArr;
        for (int i = 0; i < raw.Length; i++)
            outArr[i] = Math.Clamp((raw[i] - min) / span, 0f, 1f);
        return outArr;
    }

    /// <summary>Clamps weak/near-solid mask values and drops small disconnected foreground blobs.</summary>
    public static void RefineMask(float[] mask, int width, int height)
    {
        if (mask == null || width <= 0 || height <= 0 || mask.Length < width * height) return;
        int n = width * height;

        const float low = 0.12f, high = 0.88f;
        const float span = high - low;
        for (int i = 0; i < n; i++)
        {
            float v = mask[i];
            if (v <= low) mask[i] = 0f;
            else if (v >= high) mask[i] = 1f;
            else mask[i] = (v - low) / span;
        }

        // Drop small disconnected blobs via 8-connected component labeling.
        var compId = new int[n];
        var queue = new int[n];
        var areas = new List<int>();

        for (int i = 0; i < n; i++)
        {
            if (mask[i] <= 0f || compId[i] != 0) continue;
            int id = areas.Count + 1;
            compId[i] = id;
            int head = 0, tail = 0;
            queue[tail++] = i;

            while (head < tail)
            {
                int p = queue[head++];
                int px = p % width;
                int py = p / width;
                int x0 = px > 0 ? px - 1 : 0;
                int x1 = px + 1 < width ? px + 1 : width - 1;
                int y0 = py > 0 ? py - 1 : 0;
                int y1 = py + 1 < height ? py + 1 : height - 1;

                for (int ny = y0; ny <= y1; ny++)
                {
                    int row = ny * width;
                    for (int nx = x0; nx <= x1; nx++)
                    {
                        int np = row + nx;
                        if (compId[np] == 0 && mask[np] > 0f)
                        {
                            compId[np] = id;
                            queue[tail++] = np;
                        }
                    }
                }
            }
            areas.Add(tail);
        }

        if (areas.Count <= 1) return;
        int maxArea = 0;
        for (int i = 0; i < areas.Count; i++)
            if (areas[i] > maxArea) maxArea = areas[i];
        if (maxArea <= 0) return;

        int minArea = Math.Min(maxArea, Math.Max(32, (int)(maxArea * 0.05f)));
        for (int i = 0; i < n; i++)
        {
            int id = compId[i];
            if (id > 0 && areas[id - 1] < minArea)
                mask[i] = 0f;
        }
    }

#if WINDOWS
    const int ModelSize = 320;

    public static string RemoveBackground(string inputPath)
    {
        if (!BgRemovePack.Installed)
            throw new FormatException("Pasang add-on Hapus latar AI di Pengaturan → Add-on terlebih dahulu.");
        if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
            throw new FormatException("File gambar tidak ditemukan");

        using var orig = new Bitmap(inputPath);
        int w = orig.Width, h = orig.Height;

        var inputData = new float[3 * ModelSize * ModelSize];
        using (var small = new Bitmap(ModelSize, ModelSize, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(small))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(orig, 0, 0, ModelSize, ModelSize);
            }
            var sd = small.LockBits(new Rectangle(0, 0, ModelSize, ModelSize), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var row = new byte[sd.Stride];
                int plane = ModelSize * ModelSize;
                for (int y = 0; y < ModelSize; y++)
                {
                    Marshal.Copy(IntPtr.Add(sd.Scan0, y * sd.Stride), row, 0, row.Length);
                    for (int x = 0; x < ModelSize; x++)
                    {
                        int idx = y * ModelSize + x;
                        float r = row[x * 4 + 2] / 255f;
                        float gr = row[x * 4 + 1] / 255f;
                        float b = row[x * 4 + 0] / 255f;
                        inputData[idx] = (r - 0.485f) / 0.229f;
                        inputData[plane + idx] = (gr - 0.456f) / 0.224f;
                        inputData[plane * 2 + idx] = (b - 0.406f) / 0.225f;
                    }
                }
            }
            finally { small.UnlockBits(sd); }
        }

        using var model = LearningModel.LoadFromFilePath(BgRemovePack.ModelPath);
        LearningModelSession session;
        try { session = new LearningModelSession(model, new LearningModelDevice(LearningModelDeviceKind.Default)); }
        catch { session = new LearningModelSession(model, new LearningModelDevice(LearningModelDeviceKind.Cpu)); }

        float[] mask;
        using (session)
        {
            using var tensor = TensorFloat.CreateFromArray(new long[] { 1, 3, ModelSize, ModelSize }, inputData);
            var bind = new LearningModelBinding(session);
            bind.Bind(model.InputFeatures[0].Name, tensor);
            var eval = session.EvaluateAsync(bind, "").AsTask().GetAwaiter().GetResult();
            var outTensor = (TensorFloat)eval.Outputs[model.OutputFeatures[0].Name];
            mask = NormalizeMask(outTensor.GetAsVectorView().ToArray());
        }

        if (mask.Length < ModelSize * ModelSize)
            throw new FormatException("Hasil model AI tidak sesuai.");

        RefineMask(mask, ModelSize, ModelSize);

        using var smallMask = new Bitmap(ModelSize, ModelSize, PixelFormat.Format32bppArgb);
        var smData = smallMask.LockBits(new Rectangle(0, 0, ModelSize, ModelSize), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[smData.Stride];
            for (int y = 0; y < ModelSize; y++)
            {
                for (int x = 0; x < ModelSize; x++)
                {
                    byte v = (byte)Math.Clamp((int)Math.Round(mask[y * ModelSize + x] * 255f), 0, 255);
                    row[x * 4 + 0] = v;
                    row[x * 4 + 1] = v;
                    row[x * 4 + 2] = v;
                    row[x * 4 + 3] = 255;
                }
                Marshal.Copy(row, 0, IntPtr.Add(smData.Scan0, y * smData.Stride), row.Length);
            }
        }
        finally { smallMask.UnlockBits(smData); }

        using var fullMask = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(fullMask))
        {
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(smallMask, 0, 0, w, h);
        }

        using var dst = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(dst)) g.DrawImage(orig, 0, 0, w, h);

        int n = w * h;
        var pixels = new byte[n * 4];
        var alpha = new byte[n];

        var dData = dst.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        var mData = fullMask.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var mRow = new byte[mData.Stride];
            int rowBytes = w * 4;
            for (int y = 0; y < h; y++)
            {
                Marshal.Copy(IntPtr.Add(dData.Scan0, y * dData.Stride), pixels, y * rowBytes, rowBytes);
                Marshal.Copy(IntPtr.Add(mData.Scan0, y * mData.Stride), mRow, 0, mRow.Length);
                int baseIdx = y * w;
                for (int x = 0; x < w; x++)
                {
                    byte a = mRow[x * 4 + 0];
                    if (a <= 8) a = 0;
                    else if (a >= 247) a = 255;
                    else a = (byte)((a - 8) * 255 / (247 - 8));
                    alpha[baseIdx + x] = a;
                }
            }

            DecontaminateAndApplyAlpha(pixels, alpha, w, h);

            for (int y = 0; y < h; y++)
                Marshal.Copy(pixels, y * rowBytes, IntPtr.Add(dData.Scan0, y * dData.Stride), rowBytes);
        }
        finally
        {
            dst.UnlockBits(dData);
            fullMask.UnlockBits(mData);
        }

        var dir = Path.GetDirectoryName(inputPath) ?? Settings.Dir;
        var baseName = Path.GetFileNameWithoutExtension(inputPath);
        var outPath = ToolFiles.Free(dir, baseName + "_nobg", ".png");
        dst.Save(outPath, ImageFormat.Png);
        return outPath;
    }

    static void DecontaminateAndApplyAlpha(byte[] pixels, byte[] alpha, int w, int h)
    {
        const byte solidFgAlpha = 230;
        const uint unset = 0xFF000000u;
        int n = w * h;
        var fg = new uint[n];
        var bg = new uint[n];

        for (int i = 0; i < n; i++)
        {
            byte a = alpha[i];
            int p = i * 4;
            uint rgb = ((uint)pixels[p + 2] << 16) | ((uint)pixels[p + 1] << 8) | pixels[p + 0];
            if (a >= solidFgAlpha)
            {
                fg[i] = rgb;
                bg[i] = unset;
            }
            else if (a == 0)
            {
                fg[i] = unset;
                bg[i] = rgb;
            }
            else
            {
                fg[i] = unset;
                bg[i] = unset;
            }
        }

        PropagateNearest(fg, w, h);
        PropagateNearest(bg, w, h);

        for (int i = 0; i < n; i++)
        {
            byte a = alpha[i];
            int p = i * 4;
            if (a == 0)
            {
                pixels[p + 0] = 0;
                pixels[p + 1] = 0;
                pixels[p + 2] = 0;
                pixels[p + 3] = 0;
                continue;
            }

            pixels[p + 3] = a;
            if (a >= solidFgAlpha) continue;

            uint fgVal = fg[i];
            if ((fgVal >> 24) >= 255) continue;

            float fgR = (fgVal >> 16) & 0xFF;
            float fgG = (fgVal >> 8) & 0xFF;
            float fgB = fgVal & 0xFF;
            float af = a / 255f;

            uint bgVal = bg[i];
            if ((bgVal >> 24) < 64 && af >= 0.2f)
            {
                float bgR = (bgVal >> 16) & 0xFF;
                float bgG = (bgVal >> 8) & 0xFF;
                float bgB = bgVal & 0xFF;
                float uR = Math.Clamp((pixels[p + 2] - (1f - af) * bgR) / af, 0f, 255f);
                float uG = Math.Clamp((pixels[p + 1] - (1f - af) * bgG) / af, 0f, 255f);
                float uB = Math.Clamp((pixels[p + 0] - (1f - af) * bgB) / af, 0f, 255f);
                float t = Math.Clamp((af - 0.2f) / 0.4f, 0f, 1f);
                pixels[p + 2] = (byte)Math.Round(fgR + (uR - fgR) * t);
                pixels[p + 1] = (byte)Math.Round(fgG + (uG - fgG) * t);
                pixels[p + 0] = (byte)Math.Round(fgB + (uB - fgB) * t);
            }
            else if (af < 0.2f)
            {
                pixels[p + 2] = (byte)fgR;
                pixels[p + 1] = (byte)fgG;
                pixels[p + 0] = (byte)fgB;
            }
            else
            {
                float wFg = 1f - af;
                pixels[p + 2] = (byte)Math.Round(pixels[p + 2] * af + fgR * wFg);
                pixels[p + 1] = (byte)Math.Round(pixels[p + 1] * af + fgG * wFg);
                pixels[p + 0] = (byte)Math.Round(pixels[p + 0] * af + fgB * wFg);
            }
        }
    }

    static void PropagateNearest(uint[] map, int w, int h)
    {
        for (int y = 0; y < h; y++)
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                int i = row + x;
                uint best = map[i];
                if ((best >> 24) == 0) continue;

                if (x > 0) best = PickCloser(best, map[i - 1]);
                if (y > 0)
                {
                    int up = i - w;
                    best = PickCloser(best, map[up]);
                    if (x > 0) best = PickCloser(best, map[up - 1]);
                    if (x + 1 < w) best = PickCloser(best, map[up + 1]);
                }
                map[i] = best;
            }
        }

        for (int y = h - 1; y >= 0; y--)
        {
            int row = y * w;
            for (int x = w - 1; x >= 0; x--)
            {
                int i = row + x;
                uint best = map[i];
                if ((best >> 24) == 0) continue;

                if (x + 1 < w) best = PickCloser(best, map[i + 1]);
                if (y + 1 < h)
                {
                    int dn = i + w;
                    best = PickCloser(best, map[dn]);
                    if (x + 1 < w) best = PickCloser(best, map[dn + 1]);
                    if (x > 0) best = PickCloser(best, map[dn - 1]);
                }
                map[i] = best;
            }
        }
    }

    static uint PickCloser(uint best, uint neighbor)
    {
        uint nd = (neighbor >> 24) + 1u;
        return nd < (best >> 24) ? (nd << 24) | (neighbor & 0x00FFFFFFu) : best;
    }
#endif
}
