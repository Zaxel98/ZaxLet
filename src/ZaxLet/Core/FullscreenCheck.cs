namespace ZaxLet;

/// <summary>Pure window-style and bounds check distinguishing true fullscreen apps from maximized desktop windows.</summary>
public static class FullscreenCheck
{
    public const int WS_CAPTION = 0x00C00000;
    public const int WS_THICKFRAME = 0x00040000;
    public const int WS_POPUP = unchecked((int)0x80000000);

    public static bool IsTrueFullscreen(
        int winL, int winT, int winR, int winB,
        int monL, int monT, int monR, int monB,
        int style, bool isZoomed, string className)
    {
        if (className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "XamlExplorerHostIslandWindow")
            return false;
        if (winL > monL || winT > monT || winR < monR || winB < monB)
            return false;

        bool hasCaption = (style & WS_CAPTION) == WS_CAPTION;
        bool hasThickFrame = (style & WS_THICKFRAME) != 0;
        bool isPopup = (style & WS_POPUP) != 0;

        if (isZoomed && (hasCaption || hasThickFrame || !isPopup)) return false;
        if (!isZoomed && hasCaption && hasThickFrame) return false;
        return true;
    }
}
