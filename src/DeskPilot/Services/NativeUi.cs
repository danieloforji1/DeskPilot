using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace DeskPilot.Services;

/// <summary>Small Win32 helpers shared by every DeskPilot window.</summary>
public static class NativeUi
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const uint WDA_NONE = 0x0;
    private const uint WDA_EXCLUDEFROMCAPTURE = 0x11;

    /// <summary>
    /// Current preference from settings. When true, new windows are hidden from Snipping Tool /
    /// Win+Shift+S / screen share so the agent does not see Bloqz Pilot UI.
    /// </summary>
    public static bool ExcludeOwnWindowsFromCapture { get; set; } = true;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowDisplayAffinity(nint hwnd, uint affinity);

    /// <summary>Dark title bar on Windows 10 2004+ / 11. Call from SourceInitialized or later.</summary>
    public static void ApplyDarkTitleBar(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == 0) return;
        int on = 1;
        _ = DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int));
    }

    /// <summary>
    /// Hides or shows the window in screenshots and screen recording (Windows 10 2004+).
    /// The user still sees it on screen either way. Call from SourceInitialized or later.
    /// </summary>
    public static bool ExcludeFromCapture(Window window, bool exclude = true)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == 0) return false;
        return SetWindowDisplayAffinity(hwnd, exclude ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE);
    }

    /// <summary>Applies both helpers once the window has a handle, using the current capture preference.</summary>
    public static void Prepare(Window window, bool? excludeFromCapture = null)
    {
        var exclude = excludeFromCapture ?? ExcludeOwnWindowsFromCapture;
        void Apply()
        {
            ApplyDarkTitleBar(window);
            ExcludeFromCapture(window, exclude);
        }

        if (new WindowInteropHelper(window).Handle != 0) Apply();
        else window.SourceInitialized += (_, _) => Apply();
    }

    /// <summary>Re-applies capture exclusion to an open window after settings change.</summary>
    public static void ApplyCapturePreference(Window window) =>
        ExcludeFromCapture(window, ExcludeOwnWindowsFromCapture);
}
