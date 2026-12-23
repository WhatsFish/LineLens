using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace LineLens;

internal sealed class StudyShortcut : IDisposable
{
    private const int Id = 1;
    private readonly HwndSource source;
    private readonly Action pressed;

    public StudyShortcut(HwndSource source, Action pressed, bool alternate)
    {
        this.source = source;
        this.pressed = pressed;
        const uint controlAltNoRepeat = 0x4003, shift = 0x4;
        if (!RegisterHotKey(source.Handle, Id, alternate ? controlAltNoRepeat | shift : controlAltNoRepeat, 'L'))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        source.AddHook(HandleMessage);
    }

    private nint HandleMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        const int wmHotkey = 0x0312;
        if (message == wmHotkey && wParam == Id)
        {
            handled = true;
            pressed();
        }
        return 0;
    }

    public void Dispose()
    {
        source.RemoveHook(HandleMessage);
        UnregisterHotKey(source.Handle, Id);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint hwnd, int id);
}
