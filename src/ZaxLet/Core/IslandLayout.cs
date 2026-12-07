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

    public static IslandWinRect ComputeDockedRect(
        string dock,
        int monLeft,
        int monTop,
        int monWidth,
        int monHeight,
        int workLeft,
        int workTop,
        int workRight,
        int workBottom,
        double targetScale,
        int islandScalePct,
        int offsetDip,
        double pillWidthDip,
        double pillHeightDip,
        bool notchShape,
        double openW = 640,
        double tabH = 200,
        double tabBarH = 46,
        double flare = 12)
    {
        dock = string.IsNullOrEmpty(dock) ? "top" : dock.ToLowerInvariant();
        if (dock == "top")
            return ComputeWindowRect(monLeft, monTop, monWidth, workLeft, workRight, targetScale, islandScalePct, offsetDip, pillWidthDip, notchShape, openW, tabH, tabBarH, flare);

        double scale = targetScale > 0 ? targetScale : 1.0;
        double zoom = islandScalePct <= 0
            ? Math.Clamp(monWidth / scale / 1536.0, 0.85, 1.25)
            : Math.Clamp(islandScalePct, 75, 130) / 100.0;

        if (dock == "bottom")
        {
            double dipW = Math.Max(720, (openW + 2 * flare) * zoom + 40);
            double dipH = Math.Max(460, (tabH + tabBarH + 80) * zoom);
            int pxW = (int)Math.Round(dipW * scale);
            int pxH = (int)Math.Round(dipH * scale);
            double effPillPx = (pillWidthDip + (notchShape ? 2 * flare : 0)) * zoom * scale;
            double halfPx = effPillPx / 2.0;
            double minCx = workLeft + halfPx;
            double maxCx = workRight - halfPx;
            double cx = monLeft + monWidth / 2.0 + Math.Clamp(offsetDip, -600, 600) * scale;
            cx = minCx <= maxCx ? Math.Clamp(cx, minCx, maxCx) : (minCx + maxCx) / 2.0;
            int pxLeft = (int)Math.Round(cx - pxW / 2.0);
            int pxTop = workBottom - pxH;
            return new IslandWinRect(pxLeft, pxTop, pxW, pxH, dipW, dipH, zoom);
        }

        // left or right dock: TabBar rail sits vertically beside Host (openW + tabBarH)
        double sideOpenW = openW + tabBarH;
        double sideOpenH = tabH + 24;
        double sDipW = Math.Max(740, (sideOpenW + 2 * flare) * zoom + 40);
        double sDipH = Math.Max(360, (sideOpenH + 2 * flare) * zoom + 40);
        int sPxW = (int)Math.Round(sDipW * scale);
        int sPxH = (int)Math.Round(sDipH * scale);
        double effPillHPx = (pillHeightDip + (notchShape ? 2 * flare : 0)) * zoom * scale;
        double halfHPx = effPillHPx / 2.0;
        double minCy = workTop + halfHPx;
        double maxCy = workBottom - halfHPx;
        double cy = monTop + monHeight / 2.0 + Math.Clamp(offsetDip, -600, 600) * scale;
        cy = minCy <= maxCy ? Math.Clamp(cy, minCy, maxCy) : (minCy + maxCy) / 2.0;
        int sPxTop = (int)Math.Round(cy - sPxH / 2.0);
        int sPxLeft = dock == "right" ? workRight - sPxW : workLeft;
        return new IslandWinRect(sPxLeft, sPxTop, sPxW, sPxH, sDipW, sDipH, zoom);
    }

    public static bool IsCursorAtDockEdge(string dock, int cx, int cy, int monLeft, int monTop, int monRight, int monBottom, int workBottom, int thresholdPx)
    {
        dock = string.IsNullOrEmpty(dock) ? "top" : dock.ToLowerInvariant();
        return dock switch
        {
            "bottom" => cy >= workBottom - thresholdPx && cy <= monBottom + thresholdPx,
            "left" => cx >= monLeft - thresholdPx && cx <= monLeft + thresholdPx,
            "right" => cx >= monRight - thresholdPx && cx <= monRight + thresholdPx,
            _ => cy >= monTop - thresholdPx && cy <= monTop + thresholdPx,
        };
    }

    public static string SnapDockEdge(int cx, int cy, int workLeft, int workTop, int workRight, int workBottom, int thresholdPx = 48)
    {
        if (cy <= workTop + thresholdPx) return "top";
        if (cy >= workBottom - thresholdPx) return "bottom";
        if (cx <= workLeft + thresholdPx) return "left";
        if (cx >= workRight - thresholdPx) return "right";
        return null;
    }
}
