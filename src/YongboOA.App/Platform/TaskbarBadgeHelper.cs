using System.Runtime.InteropServices;

namespace YongboOA.App.Platform;

/// <summary>Windows 任务栏图标未读角标（基于 ITaskbarList3 + 原生 Win32 GDI32 渲染 16×16 绯红底白字 HICON）。</summary>
public sealed class TaskbarBadgeHelper : IDisposable
{
    private ITaskbarList3? _taskbar;
    private IntPtr _currentIcon;

    public TaskbarBadgeHelper()
    {
        try
        {
            var clsid = new Guid("56FDF344-FD6D-11d0-958A-006097C9A090");
            var type = Type.GetTypeFromCLSID(clsid);
            if (type != null)
            {
                _taskbar = Activator.CreateInstance(type) as ITaskbarList3;
                _taskbar?.HrInit();
            }
        }
        catch { _taskbar = null; }
    }

    public void SetBadgeCount(IntPtr hwnd, int count)
    {
        if (_taskbar == null || hwnd == IntPtr.Zero) return;
        try
        {
            if (count <= 0)
            {
                _taskbar.SetOverlayIcon(hwnd, IntPtr.Zero, null);
                DestroyCurrentIcon();
                return;
            }
            var label = count > 99 ? "99+" : count.ToString();
            var hIcon = CreateBadgeIcon(label);
            if (hIcon == IntPtr.Zero) return;
            _taskbar.SetOverlayIcon(hwnd, hIcon, $"{count} 条未读通知");
            DestroyCurrentIcon();
            _currentIcon = hIcon;
        }
        catch { }
    }

    private static IntPtr CreateBadgeIcon(string text)
    {
        const int size = 16;
        var screenDc = GetDC(IntPtr.Zero);
        var memDc = CreateCompatibleDC(screenDc);
        var maskDc = CreateCompatibleDC(screenDc);
        IntPtr colorBmp = IntPtr.Zero, maskBmp = IntPtr.Zero;
        IntPtr brush = IntPtr.Zero, pen = IntPtr.Zero, font = IntPtr.Zero;

        try
        {
            var bmi = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = size,
                    biHeight = -size,
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0
                }
            };

            colorBmp = CreateDIBSection(screenDc, ref bmi, 0, out var colorBits, IntPtr.Zero, 0);
            maskBmp = CreateBitmap(size, size, 1, 1, IntPtr.Zero);

            var oldColor = SelectObject(memDc, colorBmp);
            var oldMask = SelectObject(maskDc, maskBmp);

            var whiteBrush = GetStockObject(0);
            var rect = new RECT { Left = 0, Top = 0, Right = size, Bottom = size };
            FillRect(maskDc, ref rect, whiteBrush);

            var blackBrush = GetStockObject(4);
            var nullPen = GetStockObject(8);
            SelectObject(maskDc, blackBrush);
            SelectObject(maskDc, nullPen);
            Ellipse(maskDc, 0, 0, size, size);

            brush = CreateSolidBrush(0x003829DB); // BGR: #DB2938
            pen = CreatePen(0, 1, 0x00FFFFFF);
            SelectObject(memDc, brush);
            SelectObject(memDc, pen);
            Ellipse(memDc, 0, 0, size, size);

            font = CreateFontW(text.Length >= 3 ? -8 : text.Length == 2 ? -10 : -11, 0, 0, 0, 700, 0, 0, 0, 1, 0, 0, 4, 0, "Segoe UI");
            SelectObject(memDc, font);
            SetBkMode(memDc, 1);
            SetTextColor(memDc, 0x00FFFFFF);
            DrawTextW(memDc, text, text.Length, ref rect, 0x00000025);

            if (colorBits != IntPtr.Zero)
            {
                var px = new int[size * size];
                Marshal.Copy(colorBits, px, 0, px.Length);
                var c = (size - 1) / 2.0;
                var r2 = (size / 2.0) * (size / 2.0);
                for (var y = 0; y < size; y++)
                    for (var x = 0; x < size; x++)
                    {
                        var dx = x - c;
                        var dy = y - c;
                        var idx = y * size + x;
                        px[idx] = dx * dx + dy * dy <= r2 ? (px[idx] | unchecked((int)0xFF000000)) : 0;
                    }
                Marshal.Copy(px, 0, colorBits, px.Length);
            }

            SelectObject(memDc, oldColor);
            SelectObject(maskDc, oldMask);

            var ii = new ICONINFO { fIcon = true, hbmColor = colorBmp, hbmMask = maskBmp };
            return CreateIconIndirect(ref ii);
        }
        finally
        {
            if (font != IntPtr.Zero) DeleteObject(font);
            if (pen != IntPtr.Zero) DeleteObject(pen);
            if (brush != IntPtr.Zero) DeleteObject(brush);
            if (colorBmp != IntPtr.Zero) DeleteObject(colorBmp);
            if (maskBmp != IntPtr.Zero) DeleteObject(maskBmp);
            DeleteDC(memDc);
            DeleteDC(maskDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private void DestroyCurrentIcon()
    {
        if (_currentIcon != IntPtr.Zero) { DestroyIcon(_currentIcon); _currentIcon = IntPtr.Zero; }
    }

    public void Dispose()
    {
        DestroyCurrentIcon();
        _taskbar = null;
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount;
        public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter;
        public uint biClrUsed, biClrImportant;
    }
    [StructLayout(LayoutKind.Sequential)] private struct BITMAPINFO { public BITMAPINFOHEADER bmiHeader; public uint bmiColors; }
    [StructLayout(LayoutKind.Sequential)] private struct ICONINFO { public bool fIcon; public int xHotspot, yHotspot; public IntPtr hbmMask, hbmColor; }

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("user32.dll")] private static extern int FillRect(IntPtr hDC, ref RECT lprc, IntPtr hbr);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int DrawTextW(IntPtr hdc, string lpchText, int cchText, ref RECT lprc, uint format);
    [DllImport("user32.dll")] private static extern IntPtr CreateIconIndirect(ref ICONINFO piconinfo);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr hIcon);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateBitmap(int nWidth, int nHeight, uint nPlanes, uint nBitCount, IntPtr lpBits);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr ho);
    [DllImport("gdi32.dll")] private static extern IntPtr GetStockObject(int i);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateSolidBrush(uint color);
    [DllImport("gdi32.dll")] private static extern IntPtr CreatePen(int iStyle, int cWidth, uint color);
    [DllImport("gdi32.dll")] private static extern bool Ellipse(IntPtr hdc, int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] private static extern int SetBkMode(IntPtr hdc, int mode);
    [DllImport("gdi32.dll")] private static extern uint SetTextColor(IntPtr hdc, uint color);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFontW(int cHeight, int cWidth, int cEscapement, int cOrientation, int cWeight, uint bItalic, uint bUnderline, uint bStrikeOut, uint iCharSet, uint iOutPrecision, uint iClipPrecision, uint iQuality, uint iPitchAndFamily, string pszFaceName);

    [ComImport, Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList3
    {
        void HrInit();
        void AddTab(IntPtr hwnd);
        void DeleteTab(IntPtr hwnd);
        void ActivateTab(IntPtr hwnd);
        void SetActiveAlt(IntPtr hwnd);
        void MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fFullscreen);
        void SetProgressValue(IntPtr hwnd, ulong ullCompleted, ulong ullTotal);
        void SetProgressState(IntPtr hwnd, int tbpFlags);
        void RegisterTab(IntPtr hwndTab, IntPtr hwndMDI);
        void UnregisterTab(IntPtr hwndTab);
        void SetTabOrder(IntPtr hwndTab, IntPtr hwndInsertBefore);
        void SetTabActive(IntPtr hwndTab, IntPtr hwndMDI, uint dwReserved);
        void ThumbBarAddButtons(IntPtr hwnd, uint cButtons, IntPtr pButtons);
        void ThumbBarUpdateButtons(IntPtr hwnd, uint cButtons, IntPtr pButtons);
        void ThumbBarSetImageList(IntPtr hwnd, IntPtr himl);
        void SetOverlayIcon(IntPtr hwnd, IntPtr hIcon, [MarshalAs(UnmanagedType.LPWStr)] string? pszDescription);
        void SetThumbnailTooltip(IntPtr hwnd, [MarshalAs(UnmanagedType.LPWStr)] string? pszTip);
        void SetThumbnailClip(IntPtr hwnd, IntPtr prcClip);
    }
}
