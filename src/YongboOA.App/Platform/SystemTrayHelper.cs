using System.Runtime.InteropServices;

namespace YongboOA.App.Platform;

/// <summary>
/// 原生 Win32 系统托盘管理器（零外部依赖，Shell_NotifyIconW + SetWindowSubclass）：
/// 支持窗口收起到系统托盘继续运行上传队列、左键一键唤醒、右键原生菜单。
/// </summary>
public sealed class SystemTrayHelper : IDisposable
{
    private const uint WM_TRAYICON = 0x8000 + 0x42;
    private const uint WM_LBUTTONUP = 0x0202;
    private const uint WM_LBUTTONDBLCLK = 0x0203;
    private const uint WM_RBUTTONUP = 0x0205;
    private const uint WM_CONTEXTMENU = 0x007B;

    private const uint NIM_ADD = 0x00000000;
    private const uint NIM_MODIFY = 0x00000001;
    private const uint NIM_DELETE = 0x00000002;
    private const uint NIF_MESSAGE = 0x00000001;
    private const uint NIF_ICON = 0x00000002;
    private const uint NIF_TIP = 0x00000004;

    private const uint IMAGE_ICON = 1;
    private const uint LR_LOADFROMFILE = 0x00000010;
    private const uint MF_STRING = 0x00000000;
    private const uint MF_SEPARATOR = 0x00000800;
    private const uint TPM_RETURNCMD = 0x0100;
    private const uint TPM_RIGHTBUTTON = 0x0002;

    private const int SW_HIDE = 0;
    private const int SW_SHOW = 5;
    private const int SW_RESTORE = 9;

    private const int CMD_SHOW_HIDE = 1001;
    private const int CMD_TASKS = 1002;
    private const int CMD_INBOX = 1003;
    private const int CMD_CHECK_UPDATE = 1004;
    private const int CMD_EXIT = 1005;

    private const nuint SubclassId = 0x59425452; // "YBTR"

    private readonly IntPtr _hwnd;
    private readonly Action _onToggleVisibility;
    private readonly Action _onOpenTasks;
    private readonly Action _onOpenInbox;
    private readonly Action? _onCheckUpdate;
    private readonly Action _onExitRequested;
    private readonly SubclassProc _proc;
    private IntPtr _hIcon;
    private bool _trayAdded;
    private bool _disposed;
    private bool _isHiddenToTray;

    public bool IsHiddenToTray => _isHiddenToTray;

    public SystemTrayHelper(
        IntPtr hwnd,
        Action onToggleVisibility,
        Action onOpenTasks,
        Action onOpenInbox,
        Action onExitRequested,
        Action? onCheckUpdate = null)
    {
        _hwnd = hwnd;
        _onToggleVisibility = onToggleVisibility;
        _onOpenTasks = onOpenTasks;
        _onOpenInbox = onOpenInbox;
        _onCheckUpdate = onCheckUpdate;
        _onExitRequested = onExitRequested;

        _proc = WindowProc;
        SetWindowSubclass(_hwnd, _proc, SubclassId, IntPtr.Zero);
        InitTrayIcon();
    }

    private void InitTrayIcon()
    {
        try
        {
            var icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
            if (File.Exists(icoPath))
                _hIcon = LoadImageW(IntPtr.Zero, icoPath, IMAGE_ICON, 32, 32, LR_LOADFROMFILE);
            if (_hIcon == IntPtr.Zero)
                _hIcon = LoadIconW(IntPtr.Zero, (IntPtr)32512);

            var nid = CreateData("永箔工作台");
            nid.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
            nid.uCallbackMessage = WM_TRAYICON;
            nid.hIcon = _hIcon;
            _trayAdded = Shell_NotifyIconW(NIM_ADD, ref nid);
        }
        catch { }
    }

    public void UpdateTooltip(string text)
    {
        if (!_trayAdded || _disposed) return;
        try
        {
            var clean = text.Length > 120 ? text[..120] : text;
            var nid = CreateData(clean);
            nid.uFlags = NIF_TIP;
            Shell_NotifyIconW(NIM_MODIFY, ref nid);
        }
        catch { }
    }

    public void HideToTray()
    {
        if (_disposed) return;
        _isHiddenToTray = true;
        ShowWindow(_hwnd, SW_HIDE);
    }

    public void RestoreFromTray()
    {
        if (_disposed) return;
        _isHiddenToTray = false;
        ShowWindow(_hwnd, IsIconic(_hwnd) ? SW_RESTORE : SW_SHOW);
        SetForegroundWindow(_hwnd);
    }

    private NOTIFYICONDATAW CreateData(string tip) => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
        hWnd = _hwnd,
        uID = 1,
        szTip = tip
    };

    private IntPtr WindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, nuint uIdSubclass, IntPtr dwRefData)
    {
        if (msg == WM_TRAYICON)
        {
            var evt = (uint)(lParam.ToInt64() & 0xFFFF);
            if (evt is WM_LBUTTONUP or WM_LBUTTONDBLCLK)
            {
                if (_isHiddenToTray || IsIconic(_hwnd))
                    RestoreFromTray();
                else
                    _onToggleVisibility();
                return IntPtr.Zero;
            }
            if (evt is WM_RBUTTONUP or WM_CONTEXTMENU)
            {
                ShowContextMenu();
                return IntPtr.Zero;
            }
        }
        return DefSubclassProc(hWnd, msg, wParam, lParam);
    }

    private void ShowContextMenu()
    {
        var menu = CreatePopupMenu();
        if (menu == IntPtr.Zero) return;
        try
        {
            AppendMenuW(menu, MF_STRING, CMD_SHOW_HIDE, _isHiddenToTray ? "回到永箔工作台" : "收起到系统托盘");
            AppendMenuW(menu, MF_STRING, CMD_TASKS, "打开任务中心");
            AppendMenuW(menu, MF_STRING, CMD_INBOX, "查看通知");
            if (_onCheckUpdate != null)
                AppendMenuW(menu, MF_STRING, CMD_CHECK_UPDATE, "检查软件更新");
            AppendMenuW(menu, MF_SEPARATOR, 0, null);
            AppendMenuW(menu, MF_STRING, CMD_EXIT, "退出永箔工作台");

            GetCursorPos(out var pt);
            SetForegroundWindow(_hwnd);
            var cmd = TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON, pt.X, pt.Y, _hwnd, IntPtr.Zero);
            PostMessageW(_hwnd, 0x0000, IntPtr.Zero, IntPtr.Zero);

            switch (cmd)
            {
                case CMD_SHOW_HIDE: _onToggleVisibility(); break;
                case CMD_TASKS: RestoreFromTray(); _onOpenTasks(); break;
                case CMD_INBOX: RestoreFromTray(); _onOpenInbox(); break;
                case CMD_CHECK_UPDATE: RestoreFromTray(); _onCheckUpdate?.Invoke(); break;
                case CMD_EXIT: _onExitRequested(); break;
            }
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            if (_trayAdded)
            {
                var nid = CreateData("");
                Shell_NotifyIconW(NIM_DELETE, ref nid);
                _trayAdded = false;
            }
            RemoveWindowSubclass(_hwnd, _proc, SubclassId);
            if (_hIcon != IntPtr.Zero)
            {
                DestroyIcon(_hIcon);
                _hIcon = IntPtr.Zero;
            }
        }
        catch { }
    }

    private delegate IntPtr SubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, nuint uIdSubclass, IntPtr dwRefData);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr LoadImageW(IntPtr hInst, string name, uint type, int cx, int cy, uint fuLoad);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr LoadIconW(IntPtr hInst, IntPtr lpIconName);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr hIcon);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, uint uIDNewItem, string? lpNewItem);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr hMenu);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT lpPoint);
    [DllImport("user32.dll")] private static extern int TrackPopupMenuEx(IntPtr hMenu, uint fuFlags, int x, int y, IntPtr hWnd, IntPtr lptpm);
    [DllImport("user32.dll")] private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(IntPtr hWnd, SubclassProc pfnSubclass, nuint uIdSubclass, IntPtr dwRefData);
    [DllImport("comctl32.dll")] private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(IntPtr hWnd, SubclassProc pfnSubclass, nuint uIdSubclass);
}
