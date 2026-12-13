namespace LiveTranslate.Core.Win32;

/// <summary>
/// Configures Win32 extended window styles for game-safe borderless overlays
/// (WS_EX_TOPMOST, WS_EX_NOACTIVATE, WS_EX_TRANSPARENT, WS_EX_TOOLWINDOW).
/// </summary>
public static class OverlayWindowHelper
{
    public static void ApplyToolWindowStyle(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        int exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GwlExStyle);
        exStyle |= NativeMethods.WsExToolWindow | NativeMethods.WsExTopMost;
        NativeMethods.SetWindowLong(hwnd, NativeMethods.GwlExStyle, exStyle);
    }

    public static void SetClickThrough(IntPtr hwnd, bool clickThrough, bool noActivate = true)
    {
        if (hwnd == IntPtr.Zero) return;
        int exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GwlExStyle);
        exStyle |= NativeMethods.WsExToolWindow | NativeMethods.WsExTopMost;

        if (clickThrough)
            exStyle |= NativeMethods.WsExTransparent;
        else
            exStyle &= ~NativeMethods.WsExTransparent;

        if (noActivate)
            exStyle |= NativeMethods.WsExNoActivate;
        else
            exStyle &= ~NativeMethods.WsExNoActivate;

        NativeMethods.SetWindowLong(hwnd, NativeMethods.GwlExStyle, exStyle);
    }

    /// <summary>
    /// Excludes this overlay window from screen capture (Windows 10 2004+ / Windows 11),
    /// so Auto-Watch OCR never reads its own translated overlay even if placed directly over chat.
    /// </summary>
    public static void ExcludeFromCapture(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        NativeMethods.SetWindowDisplayAffinity(hwnd, NativeMethods.WdaExcludeFromCapture);
    }
}
