using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;

namespace LineLens;

internal sealed class TrayIcon : IDisposable
{
    internal const int Callback = 0x8000 + 72;
    internal const int Id = 1;
    private const int Add = 0, Modify = 1, Delete = 2;
    private readonly int taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly HwndSource source;
    private readonly Action restore;
    private readonly Action unavailable;
    private IconData data;
    private bool registered;
    private bool visible = true;
    internal ContextMenu Menu { get; } = new() { Placement = PlacementMode.MousePoint };

    internal TrayIcon(HwndSource source, Action restore, Action quit, Action unavailable, Action<MenuItem> populateMask, Action onboarding)
    {
        this.source = source;
        this.restore = restore;
        this.unavailable = unavailable;
        var open = new MenuItem { Header = "打开 LineLens" };
        var exit = new MenuItem { Header = "退出 LineLens" };
        open.Click += (_, _) => restore();
        exit.Click += (_, _) => quit();
        Menu.Items.Add(open);
        var tour = new MenuItem { Header = "入门体验…" };
        tour.Click += (_, _) => onboarding();
        Menu.Items.Add(tour);
        var mask = new MenuItem { Header = "遮中文" };
        Menu.Opened += (_, _) => populateMask(mask);
        Menu.Closed += (_, _) => mask.Items.Clear();
        Menu.Items.Add(mask);
        Menu.Items.Add(new Separator());
        Menu.Items.Add(exit);
        data = new IconData
        {
            Size = Marshal.SizeOf<IconData>(), Window = source.Handle, Id = Id,
            Flags = 1 | 2 | 4, // NIF_MESSAGE | NIF_ICON | NIF_TIP
            Message = Callback, Tip = "LineLens · 台词精读"
        };
        source.AddHook(HandleMessage);
        if (!EnsureRegistered()) unavailable();
    }

    internal void SetVisible(bool value)
    {
        if (visible == value) return;
        visible = value;
        if (visible)
        {
            if (!EnsureRegistered()) unavailable();
        }
        else if (registered)
        {
            Shell_NotifyIcon(Delete, ref data);
            registered = false;
        }
    }

    public bool EnsureRegistered()
    {
        // Borrow the small or large icon owned by the WPF window, including in packaged builds.
        const int getIcon = 0x007f;
        data.Icon = SendMessage(data.Window, getIcon, 2, 0);
        if (data.Icon == 0) data.Icon = SendMessage(data.Window, getIcon, 1, 0);
        if (registered && Shell_NotifyIcon(Modify, ref data)) return true;
        registered = data.Icon != 0 && Shell_NotifyIcon(Add, ref data);
        return registered;
    }

    private nint HandleMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (visible && message == taskbarCreated && taskbarCreated != 0)
        {
            if (!EnsureRegistered()) unavailable();
        }
        else if (message == Callback && wParam == Id && registered)
        {
            handled = true;
            switch ((int)lParam)
            {
                case 0x0202: // WM_LBUTTONUP
                case 0x0203: // WM_LBUTTONDBLCLK
                case 0x0400: // NIN_SELECT
                    restore();
                    break;
                case 0x0205: // WM_RBUTTONUP
                case 0x007b: // WM_CONTEXTMENU
                    Menu.IsOpen = true;
                    break;
            }
        }
        return 0;
    }

    public void Dispose()
    {
        Menu.IsOpen = false;
        source.RemoveHook(HandleMessage);
        if (registered) Shell_NotifyIcon(Delete, ref data);
        registered = false;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct IconData
    {
        public int Size;
        public nint Window;
        public int Id, Flags, Message;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public int State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string? Info;
        public int Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string? Title;
        public int InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(int action, ref IconData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string message);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessage(nint hwnd, int message, nint wParam, nint lParam);
}
