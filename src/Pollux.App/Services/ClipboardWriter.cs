using System.Runtime.InteropServices;
using Pollux.App.Interop;
using Windows.ApplicationModel.DataTransfer;
using WinClipboard = Windows.ApplicationModel.DataTransfer.Clipboard;

namespace Pollux.App.Services;

/// <summary>Puts a <see cref="DataPackage"/> on the system clipboard and keeps it there after the app exits.</summary>
internal static class ClipboardWriter
{
    /// <summary>
    /// Sets and flushes <paramref name="data"/>, retrying while another app has the clipboard open.
    /// False (and a trace entry prefixed with <paramref name="logTag"/>) when it stays busy.
    /// </summary>
    public static async Task<bool> SetAsync(DataPackage data, string logTag)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                WinClipboard.SetContent(data);
                WinClipboard.Flush();
                return true;
            }
            catch (Exception ex) when (ex is COMException or UnauthorizedAccessException)
            {
                // Another app has the clipboard open: try again shortly.
                if (attempt >= 4)
                {
                    CrashLog.Trace(logTag + ": " + ex.Message);
                    return false;
                }

                await Task.Delay(50);
            }
        }
    }
}
