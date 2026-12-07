package com.zaxlet.hp;

import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.ColorMatrix;
import android.graphics.ColorMatrixColorFilter;
import android.graphics.Matrix;
import android.graphics.Paint;

/** Pure geometry, edge detection, perspective correction, and filters for DocScannerActivity. */
public final class DocMath {
    private DocMath() {}

    /** Orders 4 arbitrary points (x0,y0..x3,y3) into [TLx,TLy, TRx,TRy, BRx,BRy, BLx,BLy]. */
    public static float[] orderCorners(float[] pts) {
        if (pts == null || pts.length < 8) return new float[]{0.08f, 0.08f, 0.92f, 0.08f, 0.92f, 0.92f, 0.08f, 0.92f};
        int tl = 0, tr = 0, br = 0, bl = 0;
        float minSum = Float.MAX_VALUE, maxSum = -Float.MAX_VALUE;
        float minDiff = Float.MAX_VALUE, maxDiff = -Float.MAX_VALUE;
        for (int i = 0; i < 4; i++) {
            float x = pts[i * 2], y = pts[i * 2 + 1];
            float sum = x + y, diff = y - x;
            if (sum < minSum) { minSum = sum; tl = i; }
            if (sum > maxSum) { maxSum = sum; br = i; }
            if (diff < minDiff) { minDiff = diff; tr = i; }
            if (diff > maxDiff) { maxDiff = diff; bl = i; }
        }
        return new float[]{
                pts[tl * 2], pts[tl * 2 + 1],
                pts[tr * 2], pts[tr * 2 + 1],
                pts[br * 2], pts[br * 2 + 1],
                pts[bl * 2], pts[bl * 2 + 1]
        };
    }

    /** Computes output [width, height] in pixels from pixel-space ordered corners. */
    public static int[] computeOutputSize(float[] c) {
        double wTop = Math.hypot(c[2] - c[0], c[3] - c[1]);
        double wBot = Math.hypot(c[4] - c[6], c[5] - c[7]);
        double hLeft = Math.hypot(c[6] - c[0], c[7] - c[1]);
        double hRight = Math.hypot(c[4] - c[2], c[5] - c[3]);
        int w = Math.max(32, (int) Math.round(Math.max(wTop, wBot)));
        int h = Math.max(32, (int) Math.round(Math.max(hLeft, hRight)));
        return new int[]{w, h};
    }

    /** Detects document quad in normalized [0..1] coordinates from ARGB pixels; falls back to 8% inset. */
    public static float[] detectCorners(int[] argb, int w, int h) {
        float[] fallback = new float[]{0.08f, 0.08f, 0.92f, 0.08f, 0.92f, 0.92f, 0.08f, 0.92f};
        if (argb == null || w < 16 || h < 16 || argb.length < w * h) return fallback;

        int[] lum = new int[w * h];
        for (int i = 0; i < w * h; i++) {
            int p = argb[i];
            int r = (p >> 16) & 0xff, g = (p >> 8) & 0xff, b = p & 0xff;
            lum[i] = (r * 30 + g * 59 + b * 11) / 100;
        }

        int marginX = Math.max(2, w / 25), marginY = Math.max(2, h / 25);
        int tlScore = -1, trScore = -1, brScore = -1, blScore = -1;
        float[] raw = new float[8];
        for (int y = marginY; y < h - marginY; y++) {
            for (int x = marginX; x < w - marginX; x++) {
                int gx = Math.abs(lum[y * w + x + 1] - lum[y * w + x - 1]);
                int gy = Math.abs(lum[(y + 1) * w + x] - lum[(y - 1) * w + x]);
                int edge = gx + gy;
                if (edge < 45) continue;
                float nx = x / (float) w, ny = y / (float) h;
                if (nx < 0.45f && ny < 0.45f && edge > tlScore) { tlScore = edge; raw[0] = nx; raw[1] = ny; }
                else if (nx > 0.55f && ny < 0.45f && edge > trScore) { trScore = edge; raw[2] = nx; raw[3] = ny; }
                else if (nx > 0.55f && ny > 0.55f && edge > brScore) { brScore = edge; raw[4] = nx; raw[5] = ny; }
                else if (nx < 0.45f && ny > 0.55f && edge > blScore) { blScore = edge; raw[6] = nx; raw[7] = ny; }
            }
        }
        if (tlScore < 0 || trScore < 0 || brScore < 0 || blScore < 0) return fallback;
        float[] ordered = orderCorners(raw);
        float areaW = Math.min(ordered[2] - ordered[0], ordered[4] - ordered[6]);
        float areaH = Math.min(ordered[7] - ordered[1], ordered[5] - ordered[3]);
        return (areaW < 0.25f || areaH < 0.25f) ? fallback : ordered;
    }

    /** Applies perspective warp using Matrix.setPolyToPoly from normalized [0..1] corners. */
    public static Bitmap warpPerspective(Bitmap src, float[] cornersNorm) {
        int sw = src.getWidth(), sh = src.getHeight();
        float[] c = new float[8];
        for (int i = 0; i < 4; i++) {
            c[i * 2] = cornersNorm[i * 2] * sw;
            c[i * 2 + 1] = cornersNorm[i * 2 + 1] * sh;
        }
        c = orderCorners(c);
        int[] outSz = computeOutputSize(c);
        int dw = Math.min(outSz[0], 2400), dh = Math.min(outSz[1], 3200);
        float[] dstPts = new float[]{0, 0, dw, 0, dw, dh, 0, dh};
        Matrix m = new Matrix();
        m.setPolyToPoly(c, 0, dstPts, 0, 4);
        Bitmap out = Bitmap.createBitmap(dw, dh, Bitmap.Config.ARGB_8888);
        Canvas canvas = new Canvas(out);
        Paint p = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG);
        canvas.drawBitmap(src, m, p);
        return out;
    }

    /** 0=Asli, 1=Warna (enhanced), 2=Abu-abu, 3=Hitam putih. */
    public static Bitmap applyFilter(Bitmap src, int mode) {
        if (mode == 0) return src.copy(Bitmap.Config.ARGB_8888, false);
        Bitmap out = Bitmap.createBitmap(src.getWidth(), src.getHeight(), Bitmap.Config.ARGB_8888);
        Canvas c = new Canvas(out);
        Paint p = new Paint();
        ColorMatrix cm = new ColorMatrix();
        if (mode == 1) {
            cm.setSaturation(1.25f);
            float scale = 1.25f, tr = -24f;
            cm.postConcat(new ColorMatrix(new float[]{
                    scale, 0, 0, 0, tr,
                    0, scale, 0, 0, tr,
                    0, 0, scale, 0, tr,
                    0, 0, 0, 1, 0
            }));
        } else if (mode == 2) {
            cm.setSaturation(0f);
        } else {
            cm.setSaturation(0f);
            float s = 2.8f, tr = -220f;
            cm.postConcat(new ColorMatrix(new float[]{
                    s, 0, 0, 0, tr,
                    0, s, 0, 0, tr,
                    0, 0, s, 0, tr,
                    0, 0, 0, 1, 0
            }));
        }
        p.setColorFilter(new ColorMatrixColorFilter(cm));
        c.drawBitmap(src, 0, 0, p);
        return out;
    }

    public static Bitmap rotate90(Bitmap src) {
        Matrix m = new Matrix();
        m.postRotate(90);
        return Bitmap.createBitmap(src, 0, 0, src.getWidth(), src.getHeight(), m, true);
    }
}
