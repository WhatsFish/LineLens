using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace LineLens;

internal sealed class TargetUnavailableException(string message, bool closed = false, bool hidden = false) : InvalidOperationException(message)
{
    public bool Closed { get; } = closed;
    public bool Hidden { get; } = hidden;
}

internal sealed record VideoWindow(nint Handle, uint ProcessId, string Title)
{
    public override string ToString() => $"{Title}  ·  {Handle:X}";

    // Only trust client coordinates when the visible DWM frame still matches this capture.
    internal System.Windows.Int32Rect? ClientArea(int width, int height)
    {
        if (DwmGetWindowAttribute(Handle, 9, out Bounds frame, Marshal.SizeOf<Bounds>()) != 0 ||
            frame.Right - frame.Left != width || frame.Bottom - frame.Top != height ||
            !GetClientRect(Handle, out var client)) return null;
        var origin = new Point();
        if (!ClientToScreen(Handle, ref origin)) return null;
        int x = origin.X - frame.Left, y = origin.Y - frame.Top;
        return x >= 0 && y >= 0 && client.Right > 0 && client.Bottom > 0 &&
            x + client.Right <= width && y + client.Bottom <= height
            ? new System.Windows.Int32Rect(x, y, client.Right, client.Bottom) : null;
    }

    public bool IsBrowser
    {
        get
        {
            using var process = Process.GetProcessById((int)ProcessId);
            return process.ProcessName.ToLowerInvariant() is "chrome" or "msedge" or "firefox" or "brave" or "opera" or "vivaldi";
        }
    }

    public static IReadOnlyList<VideoWindow> Available()
    {
        var windows = new List<VideoWindow>();
        if (!EnumWindows((hwnd, _) =>
        {
            if (Describe(hwnd) is { } window && window.ProcessId != Environment.ProcessId)
                windows.Add(window);
            return true;
        }, 0))
            throw new System.ComponentModel.Win32Exception();
        return windows;
    }

    public static VideoWindow? Foreground()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == 0 || hwnd == GetDesktopWindow()) return null;
        var window = Describe(hwnd);
        return window?.ProcessId == Environment.ProcessId ? null : window;
    }

    public void Activate()
    {
        if (Describe(Handle) == this) SetForegroundWindow(Handle);
    }

    public static VideoWindow? Describe(nint hwnd)
    {
        if (!IsWindowVisible(hwnd) || IsIconic(hwnd) || hwnd == GetShellWindow()) return null;
        const int dwmwaCloaked = 14;
        if (DwmGetWindowAttribute(hwnd, dwmwaCloaked, out int cloaked, sizeof(int)) != 0 || cloaked != 0)
            return null;
        var name = new StringBuilder(256);
        GetClassName(hwnd, name, name.Capacity);
        if (name.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
            return null;
        var title = new StringBuilder(GetWindowTextLength(hwnd) + 1);
        if (GetWindowText(hwnd, title, title.Capacity) == 0) return null;
        if (GetWindowThreadProcessId(hwnd, out uint pid) == 0) return null;
        return new VideoWindow(hwnd, pid, title.ToString());
    }

    public void Validate()
    {
        if (GetWindowThreadProcessId(Handle, out uint pid) == 0 || pid != ProcessId)
            throw new TargetUnavailableException("窗口已关闭，请重新选择。", closed: true);
        var current = Describe(Handle);
        if (current == null)
            throw new TargetUnavailableException("等待窗口恢复，或重新选择。", hidden: true);
        if (current != this)
            throw new TargetUnavailableException("标题已更改，请切回原视频或重新选择。");
    }

    private delegate bool EnumProc(nint hwnd, nint param);

    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }
    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out Bounds value, int size);
    [DllImport("user32.dll")]
    private static extern bool GetClientRect(nint hwnd, out Bounds rect);
    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(nint hwnd, ref Point point);

    [DllImport("user32.dll")]
    internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern nint GetDesktopWindow();
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EnumWindows(EnumProc callback, nint param);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")]
    private static extern nint GetShellWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint hwnd, StringBuilder text, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(nint hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint hwnd, StringBuilder text, int size);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);
    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);
}
