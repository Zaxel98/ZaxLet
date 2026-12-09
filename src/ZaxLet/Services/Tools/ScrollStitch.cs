using System;
using System.Collections.Generic;
#if WINDOWS
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
#endif

namespace ZaxLet;

/// <summary>Row-hash overlap matcher and vertical stitcher for scrolling screenshots.</summary>
public static class ScrollStitch
{
    public static int FindOverlap(ulong[] prev, ulong[] next, int minOverlap = 24)
    {
        if (prev == null || next == null || prev.Length < minOverlap + 8 || next.Length < minOverlap + 8) return 0;

        int maxOv = Math.Min(prev.Length, next.Length);
        const int edge = 4;

        // identical frame check
        if (prev.Length == next.Length)
        {
            int same = 0, total = prev.Length - edge * 2;
            for (int i = edge; i < prev.Length - edge; i++)
                if (prev[i] == next[i]) same++;
            if (total > 0 && same * 10 >= total * 9) return prev.Length;
        }

        for (int ov = maxOv - edge; ov >= minOverlap; ov--)
        {
            int pStart = prev.Length - ov;
            int cmp = ov - edge * 2;
            if (cmp < 12) continue;
            int matches = 0;
            for (int k = edge; k < ov - edge; k++)
                if (prev[pStart + k] == next[k]) matches++;
            if (matches * 10 >= cmp * 9) return ov;
        }
        return 0;
    }

#if WINDOWS
    public static ulong[] RowSignatures(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        var sigs = new ulong[h];
        int x0 = Math.Max(0, w / 10);
        int x1 = Math.Max(x0 + 1, w - Math.Max(16, w / 10));
        int step = Math.Max(1, (x1 - x0) / 32);

        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var buf = new byte[data.Stride];
            for (int y = 0; y < h; y++)
            {
                Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), buf, 0, buf.Length);
                ulong hash = 14695981039346656037UL;
                for (int x = x0; x < x1; x += step)
                {
                    int off = x * 4;
                    uint px = (uint)((buf[off] & 0xF8) | ((buf[off + 1] & 0xF8) << 8) | ((buf[off + 2] & 0xF8) << 16));
                    hash ^= px;
                    hash *= 1099511628211UL;
                }
                sigs[y] = hash;
            }
        }
        finally { bmp.UnlockBits(data); }
        return sigs;
    }

    public static Bitmap Stitch(IReadOnlyList<Bitmap> frames, int maxHeight = 12000)
    {
        if (frames == null || frames.Count == 0) return null;
        if (frames.Count == 1) return new Bitmap(frames[0]);

        var sigs = new ulong[frames.Count][];
        for (int i = 0; i < frames.Count; i++) sigs[i] = RowSignatures(frames[i]);

        var slices = new List<(Bitmap Bmp, int SrcY, int H)> { (frames[0], 0, frames[0].Height) };
        int totalH = frames[0].Height;
        int w = frames[0].Width;

        for (int i = 1; i < frames.Count && totalH < maxHeight; i++)
        {
            int ov = FindOverlap(sigs[i - 1], sigs[i]);
            if (ov >= frames[i].Height || ov == 0) continue;
            int addH = Math.Min(frames[i].Height - ov, maxHeight - totalH);
            if (addH <= 0) break;
            slices.Add((frames[i], ov, addH));
            totalH += addH;
        }

        var res = new Bitmap(w, totalH, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(res);
        int dstY = 0;
        foreach (var (bmp, srcY, h) in slices)
        {
            g.DrawImage(bmp, new Rectangle(0, dstY, w, h), new Rectangle(0, srcY, w, h), GraphicsUnit.Pixel);
            dstY += h;
        }
        return res;
    }
#endif
}
