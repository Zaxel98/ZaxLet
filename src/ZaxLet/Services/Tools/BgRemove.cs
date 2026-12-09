using System;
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
            g.DrawImage(smallMask, 0, 0, w, h);
        }

        using var dst = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(dst)) g.DrawImage(orig, 0, 0, w, h);

        var dData = dst.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        var mData = fullMask.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var dRow = new byte[dData.Stride];
            var mRow = new byte[mData.Stride];
            for (int y = 0; y < h; y++)
            {
                IntPtr dp = IntPtr.Add(dData.Scan0, y * dData.Stride);
                Marshal.Copy(dp, dRow, 0, dRow.Length);
                Marshal.Copy(IntPtr.Add(mData.Scan0, y * mData.Stride), mRow, 0, mRow.Length);
                for (int x = 0; x < w; x++)
                    dRow[x * 4 + 3] = mRow[x * 4 + 0];
                Marshal.Copy(dRow, 0, dp, dRow.Length);
            }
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
#endif
}
