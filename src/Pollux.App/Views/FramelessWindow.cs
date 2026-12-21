using System.Runtime.InteropServices;
using Pollux.App.Interop;

namespace Pollux.App.Views;

/// <summary>
/// For Snap windows that must sit on exact screen pixels: the overlay over a monitor and a Float over the area it was
/// taken from. OverlappedPresenter.SetBorderAndTitleBar(false, false) still leaves WS_DLGFRAME on the window, a light
/// frame of 3 px at 100 %, so the content would start 3 px right of and below the rectangle given to
/// AppWindow.MoveAndResize and be 6 px smaller than it. The presenter puts the style back when it is changed, so the
/// frame is taken away in WM_NCCALCSIZE instead. The window still has a caption style, so Windows would keep it at
/// least the minimum tracking size (SM_CXMINTRACK, 136 px wide at 100 %); WM_GETMINMAXINFO lowers that to 1 × 1 so
/// a Float can zoom down to 10 %.
/// </summary>
internal static unsafe class FramelessWindow
{
    /// <summary>Makes the client area the whole window, with square corners. Call after AppWindow.SetPresenter.</summary>
    public static void RemoveFrame(nint hwnd)
    {
        Native.SetWindowSubclass(hwnd, &Proc, 1, 0);
        var corner = Native.DWMWCP_DONOTROUND;
        Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_WINDOW_CORNER_PREFERENCE, &corner, sizeof(int));
        Native.SetWindowPos(hwnd, 0, 0, 0, 0, 0,
            Native.SWP_FRAMECHANGED | Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }

    /// <summary>
    /// WM_NCCALCSIZE returns the window rectangle unchanged as the client area: no non-client frame.
    /// WM_GETMINMAXINFO keeps what the presenter and Windows filled in, except the minimum size.
    /// </summary>
    [UnmanagedCallersOnly]
    private static nint Proc(nint hwnd, uint msg, nint wParam, nint lParam, nuint id, nuint data)
    {
        if (msg == Native.WM_NCCALCSIZE) return 0;
        var result = Native.DefSubclassProc(hwnd, msg, wParam, lParam);
        if (msg == Native.WM_GETMINMAXINFO) ((Native.MINMAXINFO*)lParam)->ptMinTrackSize = new Native.POINT { X = 1, Y = 1 };
        return result;
    }
}
