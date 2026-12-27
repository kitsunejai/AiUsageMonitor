using System;
using System.Runtime.InteropServices;

namespace AiUsageMonitor.Native;

public static class Win32Interop
{
    public const int GWL_EXSTYLE = -20;
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_NOACTIVATE = 0x08000000;
    public const int WS_EX_TOPMOST = 0x00000008;
    public const int WS_EX_TRANSPARENT = 0x00000020;
    public const int GWL_STYLE = -16;
    public const int WS_CAPTION = 0x00C00000;

    public static readonly IntPtr HWND_TOPMOST = new(-1);
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_SHOWWINDOW = 0x0040;

    public const uint MONITOR_DEFAULTTONEAREST = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    public enum QUERY_USER_NOTIFICATION_STATE
    {
        QUNS_NOT_PRESENT = 1,
        QUNS_BUSY = 2,
        QUNS_RUNNING_D3D_FULL_SCREEN = 3,
        QUNS_PRESENTATION_MODE = 4,
        QUNS_ACCEPTS_NOTIFICATIONS = 5,
        QUNS_QUIET_TIME = 6,
        QUNS_APP = 7
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr FindWindowEx(IntPtr hWndParent, IntPtr hWndChildAfter, string? lpszClass, string? lpszWindow);

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    public static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool IsIconic(IntPtr hWnd);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);
    private const int DWMWA_CLOAKED = 14;

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public IntPtr lParam;
    }

    [DllImport("shell32.dll")]
    private static extern IntPtr SHAppBarMessage(uint dwMessage, ref APPBARDATA pData);
    private const uint ABM_GETSTATE = 0x00000004;
    private const long ABS_AUTOHIDE = 0x0000001;

    [DllImport("shell32.dll")]
    public static extern int SHQueryUserNotificationState(out QUERY_USER_NOTIFICATION_STATE pquns);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    public static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);
    public const uint GA_ROOTOWNER = 3;

    // WinEvent hook (foreground changes) so the widget reacts immediately instead of waiting for the next poll.
    public const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    public const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    public const uint EVENT_OBJECT_SHOW = 0x8002;
    public const uint EVENT_OBJECT_HIDE = 0x8003;
    public const uint EVENT_OBJECT_REORDER = 0x8004;
    public const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
    public const int OBJID_WINDOW = 0;

    public static uint GetTaskbarProcessId()
    {
        var tray = FindWindow("Shell_TrayWnd", null);
        if (tray == IntPtr.Zero) return 0;
        GetWindowThreadProcessId(tray, out var pid);
        return pid;
    }
    public const uint WINEVENT_SKIPOWNPROCESS = 0x0002;

    public delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

    [DllImport("user32.dll")]
    public static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

    [DllImport("user32.dll")]
    public static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    // Shell surfaces (tray overflow, Start, Search, Action Center, task view, etc.).
    // Some of these are hosted in monitor-sized transparent windows and must never be treated as "fullscreen apps".
    private static readonly string[] ShellWindowClasses =
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow",
        "TopLevelWindowForOverflowXamlIsland", "NotifyIconOverflowWindow",
        "Shell_InputSwitchTopLevelWindow", "ForegroundStaging", "MultitaskingViewFrame",
        "TaskListThumbnailWnd", "Shell_Flyout", "ControlCenterWindow"
    };

    private static readonly string[] ShellProcessNames =
    {
        "explorer", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost",
        "SearchApp", "ShellHost", "TextInputHost"
    };

    private static bool IsFileExplorerClass(string className) => className is "CabinetWClass" or "ExploreWClass";

    private static bool IsShellWindow(IntPtr hwnd, out string className, out string processName)
    {
        var sb = new System.Text.StringBuilder(128);
        GetClassName(hwnd, sb, sb.Capacity);
        className = sb.ToString();
        processName = string.Empty;

        if (Array.IndexOf(ShellWindowClasses, className) >= 0)
            return true;

        // File Explorer runs in explorer.exe but is an ordinary app window that can go fullscreen (F11).
        if (IsFileExplorerClass(className))
            return false;

        try
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0) return false;
            if (pid == (uint)Environment.ProcessId) return true; // our own popup/widget
            using var proc = System.Diagnostics.Process.GetProcessById((int)pid);
            processName = proc.ProcessName;
            foreach (var name in ShellProcessNames)
            {
                if (processName.Equals(name, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch
        {
            // Process may have exited; treat as non-shell
        }

        return false;
    }

    public static void ApplyToolWindowNoActivate(IntPtr hwnd)
    {
        var exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        exStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;
        SetWindowLong(hwnd, GWL_EXSTYLE, exStyle);
    }

    public static void ApplyToolWindow(IntPtr hwnd)
    {
        var exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        exStyle |= WS_EX_TOOLWINDOW;
        SetWindowLong(hwnd, GWL_EXSTYLE, exStyle);
    }

    public static void EnsureTopMostNoActivate(IntPtr hwnd)
    {
        SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    public static bool TryGetTaskbarMetrics(out RECT taskbarRect, out RECT trayNotifyRect, out bool isTaskbarVisible)
    {
        taskbarRect = default;
        trayNotifyRect = default;
        isTaskbarVisible = false;

        var trayHwnd = FindWindow("Shell_TrayWnd", null);
        if (trayHwnd == IntPtr.Zero) return false;

        if (!GetWindowRect(trayHwnd, out taskbarRect)) return false;

        isTaskbarVisible = IsWindowVisible(trayHwnd) && taskbarRect.Width > 0 && taskbarRect.Height > 0;

        // Check if taskbar is auto-hidden off the bottom edge of its monitor
        var hMon = MonitorFromWindow(trayHwnd, MONITOR_DEFAULTTONEAREST);
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (GetMonitorInfo(hMon, ref mi))
        {
            if (taskbarRect.Top >= mi.rcMonitor.Bottom - 4)
            {
                isTaskbarVisible = false;
            }
        }

        var notifyHwnd = FindWindowEx(trayHwnd, IntPtr.Zero, "TrayNotifyWnd", null);
        // While the tray overflow is being expanded/collapsed the notify area can briefly report
        // an empty or off-taskbar rect; ignore it so the widget isn't pushed off-screen.
        if (notifyHwnd != IntPtr.Zero && GetWindowRect(notifyHwnd, out var nr) &&
            nr.Width > 0 && nr.Height > 0 &&
            nr.Left >= taskbarRect.Left && nr.Right <= taskbarRect.Right)
        {
            trayNotifyRect = nr;
        }
        else
        {
            trayNotifyRect = new RECT
            {
                Left = taskbarRect.Right - 220,
                Top = taskbarRect.Top,
                Right = taskbarRect.Right,
                Bottom = taskbarRect.Bottom
            };
        }

        return true;
    }

    [DllImport("user32.dll")]
    public static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);
    public const uint GW_HWNDPREV = 3;

    /// <summary>True if the taskbar window currently sits above <paramref name="hwnd"/> in the Z-order.</summary>
    public static bool IsTaskbarAbove(IntPtr hwnd)
    {
        var tray = FindWindow("Shell_TrayWnd", null);
        if (tray == IntPtr.Zero || hwnd == IntPtr.Zero) return false;
        var cur = hwnd;
        for (int i = 0; i < 500; i++)
        {
            cur = GetWindow(cur, GW_HWNDPREV);
            if (cur == IntPtr.Zero) return false;
            if (cur == tray) return true;
        }
        return false;
    }

    // Geometry is checked first because it is cheap; this also runs while a window is being dragged.
    private static bool IsFullscreenAppWindow(IntPtr hwnd, RECT monitor)
    {
        if (!GetWindowRect(hwnd, out var r)) return false;
        if (r.Left > monitor.Left || r.Top > monitor.Top || r.Right < monitor.Right || r.Bottom < monitor.Bottom)
            return false;

        // With an auto-hide taskbar, an ordinary maximized window also covers the whole monitor.
        if (IsZoomed(hwnd) && (GetWindowLong(hwnd, GWL_STYLE) & WS_CAPTION) == WS_CAPTION && IsTaskbarAutoHide())
            return false;

        if (IsShellWindow(hwnd, out var className, out _)) return false;
        if (IsFileExplorerClass(className)) return true;

        var owner = GetAncestor(hwnd, GA_ROOTOWNER);
        return owner == IntPtr.Zero || owner == hwnd || !IsShellWindow(owner, out _, out _);
    }

    // Walks the windows above the taskbar in Z-order, ignoring hidden, cloaked and click-through overlay windows.
    private static bool IsTaskbarCoveredByFullscreenApp(IntPtr trayHwnd, IntPtr monitorHandle, RECT monitor)
    {
        const int overlayStyles = WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
        var cur = trayHwnd;
        for (int i = 0; i < 500; i++)
        {
            cur = GetWindow(cur, GW_HWNDPREV);
            if (cur == IntPtr.Zero) return false;
            if (!IsWindowVisible(cur) || IsIconic(cur)) continue;
            if ((GetWindowLong(cur, GWL_EXSTYLE) & overlayStyles) != 0) continue;
            if (DwmGetWindowAttribute(cur, DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 && cloaked != 0) continue;
            if (MonitorFromWindow(cur, MONITOR_DEFAULTTONEAREST) != monitorHandle) continue;
            if (IsFullscreenAppWindow(cur, monitor)) return true;
        }
        return false;
    }

    private static bool IsTaskbarAutoHide()
    {
        var data = new APPBARDATA { cbSize = (uint)Marshal.SizeOf<APPBARDATA>() };
        return ((long)SHAppBarMessage(ABM_GETSTATE, ref data) & ABS_AUTOHIDE) != 0;
    }

    public static bool IsFullscreenAppActiveOnPrimaryMonitor()
    {
        try
        {
            if (SHQueryUserNotificationState(out var state) == 0)
            {
                if (state == QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN ||
                    state == QUERY_USER_NOTIFICATION_STATE.QUNS_PRESENTATION_MODE)
                {
                    return true;
                }
            }

            var trayHwnd = FindWindow("Shell_TrayWnd", null);
            if (trayHwnd == IntPtr.Zero) return false;
            var primaryMon = MonitorFromWindow(trayHwnd, MONITOR_DEFAULTTONEAREST);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(primaryMon, ref mi)) return false;

            var fg = GetForegroundWindow();
            if (fg != IntPtr.Zero && MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST) == primaryMon &&
                IsFullscreenAppWindow(fg, mi.rcMonitor))
            {
                return true;
            }

            // Another monitor may have focus, or a small dialog/overlay may sit in front of a fullscreen app on this monitor.
            return IsTaskbarCoveredByFullscreenApp(trayHwnd, primaryMon, mi.rcMonitor);
        }
        catch
        {
            return false;
        }
    }
}
