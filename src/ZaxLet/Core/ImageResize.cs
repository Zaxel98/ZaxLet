using System;

namespace ZaxLet;

public enum ImageFitMode { Crop, Stretch }

public readonly record struct CropRect(int X, int Y, int Width, int Height);

/// <summary>Pure BGR32 image dimension resolution, aspect-mismatch center cropping, and separable resizing.</summary>
public static class ImageResize
{
    public const int MinSide = 16, MaxSide = 8192;

    public static bool TryResolveDimensions(int origW, int origH, int? reqW, int? reqH, out int outW, out int outH)
    {
        outW = outH = 0;
        if (origW <= 0 || origH <= 0) return false;
        bool hasW = reqW is > 0;
        bool hasH = reqH is > 0;
        if (!hasW && !hasH) return false;

        if (hasW && hasH)
        {
            outW = Math.Clamp(reqW.Value, MinSide, MaxSide);
            outH = Math.Clamp(reqH.Value, MinSide, MaxSide);
        }
        else if (hasW)
        {
            outW = Math.Clamp(reqW.Value, MinSide, MaxSide);
            outH = Math.Clamp((int)Math.Round(origH * (double)outW / origW), MinSide, MaxSide);
        }
        else
        {
            outH = Math.Clamp(reqH.Value, MinSide, MaxSide);
            outW = Math.Clamp((int)Math.Round(origW * (double)outH / origH), MinSide, MaxSide);
        }
        return true;
    }

    public static bool AspectDiffers(int origW, int origH, int targetW, int targetH)
    {
        if (origW <= 0 || origH <= 0 || targetW <= 0 || targetH <= 0) return false;
        double rOrig = (double)origW / origH;
        double rTgt = (double)targetW / targetH;
        return Math.Abs(rTgt - rOrig) / rOrig > 0.01;
    }

    public static CropRect ComputeCenterCrop(int origW, int origH, int targetW, int targetH)
    {
        if (origW <= 0 || origH <= 0 || targetW <= 0 || targetH <= 0)
            return new CropRect(0, 0, Math.Max(0, origW), Math.Max(0, origH));

        if (origW * (long)targetH > targetW * (long)origH)
        {
            int cw = Math.Clamp((int)Math.Round(origH * (double)targetW / targetH), 1, origW);
            return new CropRect((origW - cw) / 2, 0, cw, origH);
        }
        int ch = Math.Clamp((int)Math.Round(origW * (double)targetH / targetW), 1, origH);
        return new CropRect(0, (origH - ch) / 2, origW, ch);
    }

    public static byte[] ResizeBgr32(byte[] src, int srcW, int srcH, int srcStride, int targetW, int targetH, ImageFitMode mode)
    {
        if (src == null || srcW <= 0 || srcH <= 0 || targetW <= 0 || targetH <= 0)
            return Array.Empty<byte>();

        var crop = mode == ImageFitMode.Stretch || !AspectDiffers(srcW, srcH, targetW, targetH)
            ? new CropRect(0, 0, srcW, srcH)
            : ComputeCenterCrop(srcW, srcH, targetW, targetH);

        int hStride = targetW * 4;
        var horiz = new byte[hStride * crop.Height];

        // Horizontal pass over crop region
        if (crop.Width == targetW)
        {
            for (int y = 0; y < crop.Height; y++)
            {
                int srcRow = (crop.Y + y) * srcStride + crop.X * 4;
                int dstRow = y * hStride;
                for (int x = 0; x < targetW; x++)
                {
                    int s = srcRow + x * 4, d = dstRow + x * 4;
                    horiz[d] = src[s]; horiz[d + 1] = src[s + 1]; horiz[d + 2] = src[s + 2]; horiz[d + 3] = 255;
                }
            }
        }
        else if (crop.Width > targetW)
        {
            var x0Arr = new int[targetW];
            var x1Arr = new int[targetW];
            for (int ox = 0; ox < targetW; ox++)
            {
                int x0 = (int)((long)ox * crop.Width / targetW);
                int x1 = Math.Max(x0 + 1, (int)((long)(ox + 1) * crop.Width / targetW));
                x0Arr[ox] = x0;
                x1Arr[ox] = Math.Min(crop.Width, x1);
            }
            for (int y = 0; y < crop.Height; y++)
            {
                int srcRow = (crop.Y + y) * srcStride;
                int dstRow = y * hStride;
                for (int ox = 0; ox < targetW; ox++)
                {
                    int x0 = x0Arr[ox], x1 = x1Arr[ox], cnt = x1 - x0, half = cnt >> 1;
                    int sb = 0, sg = 0, sr = 0;
                    for (int x = x0; x < x1; x++)
                    {
                        int s = srcRow + (crop.X + x) * 4;
                        sb += src[s]; sg += src[s + 1]; sr += src[s + 2];
                    }
                    int d = dstRow + ox * 4;
                    horiz[d] = (byte)((sb + half) / cnt);
                    horiz[d + 1] = (byte)((sg + half) / cnt);
                    horiz[d + 2] = (byte)((sr + half) / cnt);
                    horiz[d + 3] = 255;
                }
            }
        }
        else
        {
            for (int y = 0; y < crop.Height; y++)
            {
                int srcRow = (crop.Y + y) * srcStride;
                int dstRow = y * hStride;
                for (int ox = 0; ox < targetW; ox++)
                {
                    double gx = (targetW > 1 && crop.Width > 1) ? ox * (double)(crop.Width - 1) / (targetW - 1) : 0.0;
                    int x0 = (int)gx, x1 = Math.Min(crop.Width - 1, x0 + 1);
                    double fx = gx - x0;
                    int s0 = srcRow + (crop.X + x0) * 4, s1 = srcRow + (crop.X + x1) * 4, d = dstRow + ox * 4;
                    horiz[d] = (byte)Math.Clamp((int)Math.Round(src[s0] + (src[s1] - src[s0]) * fx), 0, 255);
                    horiz[d + 1] = (byte)Math.Clamp((int)Math.Round(src[s0 + 1] + (src[s1 + 1] - src[s0 + 1]) * fx), 0, 255);
                    horiz[d + 2] = (byte)Math.Clamp((int)Math.Round(src[s0 + 2] + (src[s1 + 2] - src[s0 + 2]) * fx), 0, 255);
                    horiz[d + 3] = 255;
                }
            }
        }

        // Vertical pass from horiz -> dst
        if (crop.Height == targetH) return horiz;

        var dst = new byte[hStride * targetH];
        if (crop.Height > targetH)
        {
            for (int oy = 0; oy < targetH; oy++)
            {
                int y0 = (int)((long)oy * crop.Height / targetH);
                int y1 = Math.Min(crop.Height, Math.Max(y0 + 1, (int)((long)(oy + 1) * crop.Height / targetH)));
                int cnt = y1 - y0, half = cnt >> 1, dstRow = oy * hStride;
                for (int ox = 0; ox < targetW; ox++)
                {
                    int sb = 0, sg = 0, sr = 0, col = ox * 4;
                    for (int y = y0; y < y1; y++)
                    {
                        int s = y * hStride + col;
                        sb += horiz[s]; sg += horiz[s + 1]; sr += horiz[s + 2];
                    }
                    int d = dstRow + col;
                    dst[d] = (byte)((sb + half) / cnt);
                    dst[d + 1] = (byte)((sg + half) / cnt);
                    dst[d + 2] = (byte)((sr + half) / cnt);
                    dst[d + 3] = 255;
                }
            }
        }
        else
        {
            for (int oy = 0; oy < targetH; oy++)
            {
                double gy = (targetH > 1 && crop.Height > 1) ? oy * (double)(crop.Height - 1) / (targetH - 1) : 0.0;
                int y0 = (int)gy, y1 = Math.Min(crop.Height - 1, y0 + 1);
                double fy = gy - y0;
                int r0 = y0 * hStride, r1 = y1 * hStride, dstRow = oy * hStride;
                for (int ox = 0; ox < targetW; ox++)
                {
                    int col = ox * 4, s0 = r0 + col, s1 = r1 + col, d = dstRow + col;
                    dst[d] = (byte)Math.Clamp((int)Math.Round(horiz[s0] + (horiz[s1] - horiz[s0]) * fy), 0, 255);
                    dst[d + 1] = (byte)Math.Clamp((int)Math.Round(horiz[s0 + 1] + (horiz[s1 + 1] - horiz[s0 + 1]) * fy), 0, 255);
                    dst[d + 2] = (byte)Math.Clamp((int)Math.Round(horiz[s0 + 2] + (horiz[s1 + 2] - horiz[s0 + 2]) * fy), 0, 255);
                    dst[d + 3] = 255;
                }
            }
        }
        return dst;
    }
}
