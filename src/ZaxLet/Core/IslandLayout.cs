using System;

namespace ZaxLet;

public readonly record struct IslandWinRect(int PxLeft, int PxTop, int PxWidth, int PxHeight, double DipWidth, double DipHeight, double Zoom);

/// <summary>Pure Per-Monitor DPI layout calculation for the island window.</summary>
public static class IslandLayout
{
    public static IslandWinRect ComputeWindowRect(
        int monLeft,
        int monTop,
        int monWidth,
        int workLeft,
        int workRight,
        double targetScale,
        int islandScalePct,
        int offsetXDip,
        double pillDipW,
        bool notchShape,
        double openW = 640,
        double tabH = 200,
        double tabBarH = 46,
        double flare = 12)
    {
        double scale = targetScale > 0 ? targetScale : 1.0;
        double zoom = islandScalePct <= 0
            ? Math.Clamp(monWidth / scale / 1536.0, 0.85, 1.25)
            : Math.Clamp(islandScalePct, 75, 130) / 100.0;
        double dipW = Math.Max(720, (openW + 2 * flare) * zoom + 40);
        double dipH = Math.Max(460, (tabH + tabBarH + 80) * zoom);
        int pxW = (int)Math.Round(dipW * scale);
        int pxH = (int)Math.Round(dipH * scale);
        double effPillPx = (pillDipW + (notchShape ? 2 * flare : 0)) * zoom * scale;
        double halfPx = effPillPx / 2.0;
        double minCx = workLeft + halfPx;
        double maxCx = workRight - halfPx;
        double cx = monLeft + monWidth / 2.0 + Math.Clamp(offsetXDip, -600, 600) * scale;
        cx = minCx <= maxCx ? Math.Clamp(cx, minCx, maxCx) : (minCx + maxCx) / 2.0;
        int pxLeft = (int)Math.Round(cx - pxW / 2.0);
        return new IslandWinRect(pxLeft, monTop, pxW, pxH, dipW, dipH, zoom);
    }

    public static int[] SecondaryMonitorIndices(int screenCount, int primaryIdx, bool allMonitors)
    {
        if (!allMonitors || screenCount <= 1) return Array.Empty<int>();
        int p = primaryIdx >= 0 && primaryIdx < screenCount ? primaryIdx : 0;
        var list = new System.Collections.Generic.List<int>(screenCount - 1);
        for (int i = 0; i < screenCount; i++)
            if (i != p) list.Add(i);
        return list.ToArray();
    }

    public static int PickMonitorForPoint(int px, int py, (int Left, int Top, int Right, int Bottom)[] bounds)
    {
        if (bounds == null || bounds.Length == 0) return -1;
        for (int i = 0; i < bounds.Length; i++)
        {
            var b = bounds[i];
            if (px >= b.Left && px < b.Right && py >= b.Top && py < b.Bottom) return i;
        }
        return 0;
    }
}
