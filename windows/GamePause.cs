using System;
using System.Runtime.InteropServices;
using System.Text;

/// Only the foreground window matters. No process names, module scans or game hooks.
static class GamePause
{
    const int EdgeTolerance = 2;
    const int BusyFullScreen = 2;  // QUNS_BUSY
    const int D3DFullScreen = 3;   // QUNS_RUNNING_D3D_FULL_SCREEN
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr window, int flags);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out Native.RECT rect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window, ref Native.POINT point);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);

    /// True when Snipping Tool or ScreenClippingHost is the active foreground window
    /// (covers Win+Shift+S, PrtSc on Windows 11, and the Snipping Tool app window).
    /// Does not hide the pet during Discord/OBS screen sharing.
    public static bool IsScreenshotPicker(IntPtr window)
    {
        if (window == IntPtr.Zero) return false;
        GetWindowThreadProcessId(window, out uint pid);
        if (pid == 0) return false;
        try
        {
            using (var p = System.Diagnostics.Process.GetProcessById((int)pid))
            {
                string n = p.ProcessName;
                return n.Equals("ScreenClippingHost", StringComparison.OrdinalIgnoreCase) ||
                       n.Equals("SnippingTool", StringComparison.OrdinalIgnoreCase);
            }
        }
        catch (Exception e) when (e is ArgumentException || e is InvalidOperationException || e is System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    /// Compare the drawable area with the entire monitor, including the taskbar.
    /// A maximized window's outer frame can extend beyond the monitor.
    internal static bool Covers(Native.RECT client, Native.RECT screen) =>
        client.l <= screen.l + EdgeTolerance && client.t <= screen.t + EdgeTolerance &&
        client.r >= screen.r - EdgeTolerance && client.b >= screen.b - EdgeTolerance;

    /// Tight full-monitor match so custom-chrome apps respecting an auto-hidden
    /// taskbar's 1-2 px edge strip are not mistaken for borderless fullscreen games.
    internal static bool CoversExactly(Native.RECT client, Native.RECT screen) =>
        client.l <= screen.l && client.t <= screen.t &&
        client.r >= screen.r && client.b >= screen.b;

    /// Browsers and Electron shells: visible when normally maximized, paused in true
    /// edge-to-edge fullscreen (such as YouTube fullscreen video or F11).
    internal static bool IsBrowser(string kind) =>
        kind.StartsWith("Chrome_WidgetWin_", StringComparison.Ordinal) ||
        kind == "MozillaWindowClass" || kind == "IEFrame";

    /// Exclude desktop surfaces, taskbar flyouts, browsers, and common desktop apps
    /// (WhatsApp/UWP/WinUI, Steam UI, Explorer, Terminal).
    internal static bool KeepVisible(string kind) =>
        IsBrowser(kind) ||
        kind == "ApplicationFrameWindow" || kind == "WinUIDesktopWin32WindowClass" ||
        kind == "Windows.UI.Core.CoreWindow" ||
        kind == "CabinetWClass" || kind == "CASCADIA_HOSTING_WINDOW_CLASS" ||
        kind == "vguiPopupWindow" ||
        kind == "Progman" || kind == "WorkerW" ||
        kind == "Shell_TrayWnd" || kind == "Shell_SecondaryTrayWnd" ||
        kind == "NotifyIconOverflowWindow" || kind == "TopLevelWindowForOverflowXamlIsland" ||
        kind == "ControlCenterWindow" || kind == "XamlExplorerHostIslandWindow";

    /// True when a browser (Chrome, Edge, Brave, Firefox) is in edge-to-edge fullscreen
    /// such as YouTube fullscreen video or F11, even if WS_MAXIMIZE remains set.
    public static bool IsFullScreenBrowser(IntPtr window)
    {
        if (window == IntPtr.Zero || !GetClientRect(window, out var client)) return false;

        var name = new StringBuilder(256);
        if (GetClassName(window, name, name.Capacity) <= 0 || !IsBrowser(name.ToString())) return false;

        var origin = new Native.POINT();
        var monitor = new Native.MONITORINFO { size = Marshal.SizeOf(typeof(Native.MONITORINFO)) };
        if (!ClientToScreen(window, ref origin) ||
            !Native.GetMonitorInfo(MonitorFromWindow(window, 0), ref monitor)) return false;

        client.l = origin.x;
        client.t = origin.y;
        client.r += origin.x;
        client.b += origin.y;

        bool busyFull = Native.SHQueryUserNotificationState(out int bs) == 0 && (bs == BusyFullScreen || bs == D3DFullScreen);
        if (busyFull && Covers(client, monitor.all)) return true;
        bool taskbarHidden = Covers(monitor.work, monitor.all);
        return !taskbarHidden && CoversExactly(client, monitor.all);
    }

    /// The caller checks focus changes immediately and also rechecks in-place resizes.
    public static bool Matches(IntPtr window)
    {
        if (window == IntPtr.Zero || IsZoomed(window) || !GetClientRect(window, out var client)) return false;

        var name = new StringBuilder(256);
        if (GetClassName(window, name, name.Capacity) <= 0 || KeepVisible(name.ToString())) return false;

        var origin = new Native.POINT();
        var monitor = new Native.MONITORINFO { size = Marshal.SizeOf(typeof(Native.MONITORINFO)) };
        if (!ClientToScreen(window, ref origin) ||
            !Native.GetMonitorInfo(MonitorFromWindow(window, 0), ref monitor)) return false;

        client.l = origin.x;
        client.t = origin.y;
        client.r += origin.x;
        client.b += origin.y;

        bool d3dFullScreen = Native.SHQueryUserNotificationState(out int state) == 0 && state == D3DFullScreen;
        if (d3dFullScreen) return Covers(client, monitor.all);

        // Borderless fullscreen games cover the full monitor without a caption or sizing border.
        // Using exact bounds prevents false pauses on custom-chrome apps with an auto-hidden taskbar.
        const int Style = -16, Caption = 0x00C00000, ThickFrame = 0x00040000;
        int style = GetWindowLong(window, Style);
        return style != 0 && (style & (Caption | ThickFrame)) == 0 && CoversExactly(client, monitor.all);
    }
}
